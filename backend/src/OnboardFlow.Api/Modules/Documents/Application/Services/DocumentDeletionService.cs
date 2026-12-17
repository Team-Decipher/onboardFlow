using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Documents.Application.Abstractions;
using OnboardFlow.Api.Modules.Documents.Application.DTOs;
using OnboardFlow.Api.Modules.Documents.Domain;
using OnboardFlow.Api.Modules.Documents.Infrastructure;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Documents.Application.Services;

public sealed record DeleteDocumentRequest(string? Reason);
public sealed record DeletedDocumentDto(Guid DocumentId, Guid ChecklistItemId, string Status);

public sealed class DeleteDocumentValidator : AbstractValidator<DeleteDocumentRequest>
{
    public DeleteDocumentValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().WithMessage("A deletion reason is required.")
            .MaximumLength(500);
    }
}

public sealed class DocumentDeletionService(
    AppDbContext app, ICurrentUser user, IValidator<DeleteDocumentRequest> validator)
{
    public async Task<DocumentOperationResult<DeletedDocumentDto>> DeleteAsync(
        Guid caseId, Guid documentId, DeleteDocumentRequest request, CancellationToken ct)
    {
        if (user.UserId is not Guid actor ||
            !(user.IsInRole(AppRoles.Administrator) || user.IsInRole(AppRoles.OnboardingManager)))
            return DocumentOperationResult<DeletedDocumentDto>.Fail(403, null, "Forbidden", "Deletion is not permitted.");

        request = request with { Reason = request.Reason?.Trim() };
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return DocumentOperationResult<DeletedDocumentDto>.Fail(400, "invalid_reason", "Invalid reason",
                validation.Errors[0].ErrorMessage);

        // Both schemas live in the same database. Enlist the document context in the case transaction.
        await using var tx = await app.Database.BeginTransactionAsync(ct);
        await using var docs = new DocumentsDbContext(new DbContextOptionsBuilder<DocumentsDbContext>()
            .UseNpgsql(app.Database.GetDbConnection()).Options);
        await docs.Database.UseTransactionAsync(tx.GetDbTransaction(), ct);

        var document = await docs.Documents.Include(d => d.Versions.OrderByDescending(v => v.VersionNumber).Take(1))
            .SingleOrDefaultAsync(d => d.Id == documentId && d.CaseId == caseId, ct);
        var item = document is null ? null : await app.OnboardingCaseItems.SingleOrDefaultAsync(
            i => i.Id == document.ChecklistItemId && i.OnboardingCaseId == caseId, ct);
        if (document is null || item is null)
            return DocumentOperationResult<DeletedDocumentDto>.Fail(404, "document_not_found", "Not Found", "Document not found.");

        var now = DateTime.UtcNow;
        document.IsDeleted = true;
        document.DeletedAt = now;
        document.DeletedByUserId = actor;
        document.DeletedReason = request.Reason;

        // The partial unique index allows only one active document per case item.
        item.UploadedFileName = null;
        item.Status = OnboardingItemStatuses.NotUploaded;
        item.UpdatedAtUtc = now;
        var pending = await app.ApprovalSteps.Where(s => s.CaseChecklistItemId == item.Id &&
            s.Status == ApprovalStepStatus.Pending && (s.DocumentId == documentId || s.DocumentId == null)).ToListAsync(ct);
        foreach (var step in pending)
        {
            step.Status = ApprovalStepStatus.Cancelled;
            step.UpdatedAtUtc = now;
            step.RowVersion = Guid.NewGuid();
        }

        app.AuditLogs.Add(new AuditEntry
        {
            Action = "DocumentDeleted", ActorId = actor.ToString(), RelatedCaseId = caseId,
            ActorRole = user.IsInRole(AppRoles.Administrator) ? AppRoles.Administrator : AppRoles.OnboardingManager,
            TargetEntity = nameof(Document), TargetId = documentId.ToString(), TimestampUtc = now,
            Details = System.Text.Json.JsonSerializer.Serialize(new
            {
                FileName = document.Versions.FirstOrDefault()?.OriginalFileName ?? item.DocumentName,
                request.Reason
            })
        });

        try
        {
            await docs.SaveChangesAsync(ct);
            await app.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return DocumentOperationResult<DeletedDocumentDto>.Fail(409, "document_changed", "Conflict",
                "The submission changed. Refresh the case and try again.");
        }
        return DocumentOperationResult<DeletedDocumentDto>.Ok(200, new(documentId, item.Id, item.Status));
    }
}
