using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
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
        Guid caseId, Guid documentId, DeleteDocumentRequest? request, CancellationToken ct)
    {
        if (user.UserId is not Guid actor)
            return DocumentOperationResult<DeletedDocumentDto>.Fail(401, null, "Unauthorized", "Authentication is required.");
        if (!(user.IsInRole(AppRoles.Administrator) || user.IsInRole(AppRoles.OnboardingManager)))
            return DocumentOperationResult<DeletedDocumentDto>.Fail(403, null, "Forbidden", "Deletion is not permitted.");

        request ??= new(null);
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
        if (document is not null)
            await app.LockCaseAndItemAsync(caseId, document.ChecklistItemId, ct);
        var item = document is null ? null : await app.OnboardingCaseItems.Include(i => i.OnboardingCase).SingleOrDefaultAsync(
            i => i.Id == document.ChecklistItemId && i.OnboardingCaseId == caseId, ct);
        if (document is null || item is null)
            return DocumentOperationResult<DeletedDocumentDto>.Fail(404, "document_not_found", "Not Found", "Document not found.");

        var identity = await app.Users.Where(u => u.Id == actor)
            .Select(u => new { u.FullName, u.Email }).SingleOrDefaultAsync(ct);
        if (identity is null)
            return DocumentOperationResult<DeletedDocumentDto>.Fail(401, null, "Unauthorized", "User account not found.");

        // Decisions lock the step first. Never wait for that lock while holding the case.
        List<ApprovalStep> pending;
        try
        {
            pending = await app.ApprovalSteps.FromSqlInterpolated($"""
                SELECT * FROM "ApprovalSteps"
                WHERE "CaseChecklistItemId" = {item.Id} AND "Status" = 'Pending'
                  AND ("DocumentId" = {documentId} OR "DocumentId" IS NULL)
                FOR UPDATE NOWAIT
                """).ToListAsync(ct);
        }
        catch (Exception ex) when (ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable })
        {
            await tx.RollbackAsync(CancellationToken.None);
            return DocumentOperationResult<DeletedDocumentDto>.Fail(409, "document_changed", "Conflict",
                "This submission is being reviewed. Refresh the case and try again.");
        }

        var now = DateTime.UtcNow;
        if (item.IsRequired && item.OnboardingCase is { } parent &&
            string.Equals(parent.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            parent.Status = "In review";
            parent.UpdatedAtUtc = now;
        }
        document.IsDeleted = true;
        document.DeletedAt = now;
        document.DeletedByUserId = actor;
        document.DeletedReason = request.Reason;

        // The partial unique index allows only one active document per case item.
        item.UploadedFileName = null;
        item.Status = OnboardingItemStatuses.NotUploaded;
        item.UpdatedAtUtc = now;
        foreach (var step in pending)
        {
            step.Status = ApprovalStepStatus.Cancelled;
            step.UpdatedAtUtc = now;
            step.RowVersion = Guid.NewGuid();
        }

        var fileName = document.Versions.FirstOrDefault()?.OriginalFileName ?? item.DocumentName;
        app.AuditLogs.Add(new AuditEntry
        {
            Action = "DocumentDeleted", ActorId = actor.ToString(), RelatedCaseId = caseId,
            ActorName = identity.FullName, ActorEmail = identity.Email,
            ActorRole = user.IsInRole(AppRoles.Administrator) ? AppRoles.Administrator : AppRoles.OnboardingManager,
            TargetEntity = nameof(Document), TargetId = documentId.ToString(), TimestampUtc = now,
            Details = $"Deleted '{fileName}' from '{item.DocumentName}'. Reason: {request.Reason}"
        });

        try
        {
            await docs.SaveChangesAsync(ct);
            await app.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return DocumentOperationResult<DeletedDocumentDto>.Fail(409, "document_changed", "Conflict",
                "The submission changed. Refresh the case and try again.");
        }
        return DocumentOperationResult<DeletedDocumentDto>.Ok(200, new(documentId, item.Id, item.Status));
    }
}
