using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Services;
using OnboardFlow.Api.Modules.Documents.Application.Abstractions;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Documents.Infrastructure;

public sealed class CaseAccessAdapter : ICaseAccess
{
    private readonly AppDbContext _appDb;

    public CaseAccessAdapter(AppDbContext appDb)
    {
        _appDb = appDb;
    }

    public Task<bool> CaseExistsAsync(Guid caseId, CancellationToken ct = default) =>
        _appDb.OnboardingCases.AsNoTracking().AnyAsync(c => c.Id == caseId, ct);

    public async Task<bool> CanClientAccessCaseAsync(Guid userId, Guid caseId, CancellationToken ct = default)
    {
        var user = await _appDb.Users
            .AsNoTracking()
            .Where(u => u.Id == userId && u.IsActive)
            .Select(u => new { u.ClientOrganisationId })
            .FirstOrDefaultAsync(ct);

        if (user is null)
        {
            return false;
        }

        return await _appDb.OnboardingCases
            .AsNoTracking()
            .AnyAsync(c => c.Id == caseId &&
                           (c.OwnerUserId == userId ||
                            (user.ClientOrganisationId != null && c.ClientOrganisationId == user.ClientOrganisationId)),
                ct);
    }

    public Task<bool> CanReviewerDownloadAsync(
        Guid userId, Guid caseId, Guid checklistItemId, Guid documentId, Guid versionId, int versionNumber,
        CancellationToken ct = default) =>
        _appDb.ApprovalSteps.AsNoTracking().AnyAsync(step =>
            step.ReviewerId == userId && step.OnboardingCaseId == caseId &&
            step.CaseChecklistItemId == checklistItemId &&
            (step.Status == ApprovalStepStatus.Pending || step.Status == ApprovalStepStatus.Approved ||
             step.Status == ApprovalStepStatus.Rejected) &&
            (step.DocumentVersionId == versionId ||
             (step.DocumentVersionId == null && (step.DocumentId == documentId || step.DocumentId == null) &&
              step.DocumentVersionNumber == versionNumber)), ct);

    public Task<bool> ChecklistItemBelongsToCaseAsync(Guid caseId, Guid checklistItemId, CancellationToken ct = default) =>
        _appDb.OnboardingCaseItems
            .AsNoTracking()
            .AnyAsync(i => i.Id == checklistItemId && i.OnboardingCaseId == caseId, ct);

    public Task<string?> GetChecklistItemStatusAsync(Guid checklistItemId, CancellationToken ct = default) =>
        _appDb.OnboardingCaseItems
            .AsNoTracking()
            .Where(i => i.Id == checklistItemId)
            .Select(i => i.Status)
            .FirstOrDefaultAsync(ct);

    public Task<int?> GetLastRejectedVersionAsync(
        Guid caseId, Guid checklistItemId, Guid documentId, CancellationToken ct = default) =>
        _appDb.ApprovalSteps.AsNoTracking()
            .Where(step => step.OnboardingCaseId == caseId && step.CaseChecklistItemId == checklistItemId &&
                           (step.DocumentId == documentId || step.DocumentId == null) &&
                           step.Status == ApprovalStepStatus.Rejected)
            .MaxAsync(step => (int?)step.DocumentVersionNumber, ct);

    public async Task<IReadOnlyDictionary<Guid, string>> GetUserNamesAsync(
        IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        return await _appDb.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }
}

public sealed class ChecklistItemReaderAdapter : IChecklistItemReader
{
    private readonly AppDbContext _appDb;

    public ChecklistItemReaderAdapter(AppDbContext appDb)
    {
        _appDb = appDb;
    }

    public async Task<ChecklistItemInfo?> GetItemAsync(Guid itemId, CancellationToken ct = default)
    {
        return await _appDb.OnboardingCaseItems
            .AsNoTracking()
            .Where(i => i.Id == itemId)
            .Select(i => new ChecklistItemInfo(
                i.Id,
                i.DocumentName,
                i.IsRequired,
                i.DueDate,
                i.AssignedReviewerId))
            .FirstOrDefaultAsync(ct);
    }
}

public sealed class HttpContextCurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpContextCurrentUser(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public Guid? UserId
    {
        get
        {
            var principal = _httpContextAccessor.HttpContext?.User;
            var raw = principal?.FindFirstValue(ClaimTypes.NameIdentifier)
                      ?? principal?.FindFirstValue("sub");
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public bool IsInRole(string role) =>
        _httpContextAccessor.HttpContext?.User?.IsInRole(role) ?? false;
}

public sealed class AuditWriterAdapter : IAuditWriter
{
    private readonly AppDbContext _appDb;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public AuditWriterAdapter(AppDbContext appDb, IHttpContextAccessor httpContextAccessor)
    {
        _appDb = appDb;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task WriteAsync(Guid actorId, string action, string entityType, Guid entityId, CancellationToken ct = default)
    {
        var user = _httpContextAccessor.HttpContext?.User;
        var entry = new AuditEntry
        {
            Action = action,
            ActorId = actorId.ToString(),
            ActorEmail = user?.FindFirstValue(ClaimTypes.Email),
            ActorRole = user?.FindFirstValue(ClaimTypes.Role),
            TargetEntity = entityType,
            TargetId = entityId.ToString(),
            TimestampUtc = DateTime.UtcNow
        };

        _appDb.AuditLogs.Add(entry);
        await _appDb.SaveChangesAsync(ct);
    }
}

public sealed class DocumentApprovalRouterAdapter : IDocumentApprovalRouter
{
    private readonly IApprovalRoutingService _approvalRoutingService;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public DocumentApprovalRouterAdapter(
        IApprovalRoutingService approvalRoutingService,
        IHttpContextAccessor httpContextAccessor)
    {
        _approvalRoutingService = approvalRoutingService;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task<DocumentRoutingOutcome> RouteAfterUploadAsync(
        Guid caseId,
        Guid checklistItemId,
        Guid documentId,
        Guid documentVersionId,
        int versionNumber,
        string fileName,
        Guid actorId,
        CancellationToken ct = default)
    {
        var user = _httpContextAccessor.HttpContext?.User;
        var actorName = user?.FindFirstValue(ClaimTypes.Name) ?? user?.FindFirstValue("name");
        var actorEmail = user?.FindFirstValue(ClaimTypes.Email) ?? user?.FindFirstValue("email");
        var actorRole = user?.FindFirstValue(ClaimTypes.Role) ?? user?.FindFirstValue("role");

        var result = await _approvalRoutingService.RouteDocumentToReviewerAsync(
            new RouteDocumentCommand(
                CaseId: caseId,
                ChecklistItemId: checklistItemId,
                DocumentId: documentId,
                DocumentVersionId: documentVersionId,
                DocumentVersionNumber: versionNumber,
                UploadedFileName: fileName,
                ActorId: actorId,
                ActorName: actorName,
                ActorEmail: actorEmail,
                ActorRole: actorRole),
            ct);

        return new DocumentRoutingOutcome(
            result.Routed,
            string.IsNullOrWhiteSpace(result.Status) ? null : result.Status,
            result.ApprovalStep?.Id,
            result.Warning);
    }
}
