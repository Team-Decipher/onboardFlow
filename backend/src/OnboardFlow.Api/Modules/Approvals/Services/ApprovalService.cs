using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Tier 2 business logic service for US-28: Approve Document.
/// </summary>
public sealed class ApprovalService : IApprovalService
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> InMemoryStepLocks = new();

    private readonly AppDbContext _context;
    private readonly TimeProvider _timeProvider;

    public ApprovalService(AppDbContext context, TimeProvider? timeProvider = null)
    {
        _context = context;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ApproveStepResult> ApproveStepAsync(
        ApproveStepCommand command,
        CancellationToken ct = default)
    {
        var normalizedComment = string.IsNullOrWhiteSpace(command.Comment)
            ? null
            : command.Comment.Trim();

        if (_context.Database.IsRelational())
        {
            return await ApproveRelationalAsync(command, normalizedComment, ct);
        }

        return await ApproveInMemoryAsync(command, normalizedComment, ct);
    }

    private async Task<ApproveStepResult> ApproveRelationalAsync(
        ApproveStepCommand command,
        string? normalizedComment,
        CancellationToken ct)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);

        var step = await _context.ApprovalSteps
            .Include(s => s.CaseChecklistItem)
            .FirstOrDefaultAsync(s => s.Id == command.ApprovalStepId, ct);

        var validationFailure = ValidateStepForApproval(step, command.ReviewerUserId);
        if (validationFailure is not null)
        {
            return validationFailure;
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        // Atomic conditional update ensures concurrent requests cannot both approve the same Pending step.
        var affectedRows = await _context.ApprovalSteps
            .Where(s => s.Id == command.ApprovalStepId && s.Status == ApprovalStepStatus.Pending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.Status, ApprovalStepStatus.Approved)
                .SetProperty(s => s.ApprovedByUserId, command.ReviewerUserId)
                .SetProperty(s => s.ReviewedAtUtc, utcNow)
                .SetProperty(s => s.UpdatedAtUtc, utcNow)
                .SetProperty(s => s.DecisionComment, normalizedComment), ct);

        if (affectedRows == 0)
        {
            await transaction.RollbackAsync(ct);
            return ConflictResult();
        }

        var checklistItemStatus = await UpdateChecklistItemAndAuditAsync(
            step!,
            command,
            normalizedComment,
            utcNow,
            ct);

        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return ApprovedResult(step!, checklistItemStatus, command.ReviewerUserId, utcNow, normalizedComment);
    }

    private async Task<ApproveStepResult> ApproveInMemoryAsync(
        ApproveStepCommand command,
        string? normalizedComment,
        CancellationToken ct)
    {
        var stepLock = InMemoryStepLocks.GetOrAdd(command.ApprovalStepId, _ => new SemaphoreSlim(1, 1));
        await stepLock.WaitAsync(ct);

        try
        {
            var step = await _context.ApprovalSteps
                .Include(s => s.CaseChecklistItem)
                .FirstOrDefaultAsync(s => s.Id == command.ApprovalStepId, ct);

            var validationFailure = ValidateStepForApproval(step, command.ReviewerUserId);
            if (validationFailure is not null)
            {
                return validationFailure;
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            step!.Status = ApprovalStepStatus.Approved;
            step.ApprovedByUserId = command.ReviewerUserId;
            step.ReviewedAtUtc = utcNow;
            step.UpdatedAtUtc = utcNow;
            step.DecisionComment = normalizedComment;

            var checklistItemStatus = await UpdateChecklistItemAndAuditAsync(
                step,
                command,
                normalizedComment,
                utcNow,
                ct);

            await _context.SaveChangesAsync(ct);

            return ApprovedResult(step, checklistItemStatus, command.ReviewerUserId, utcNow, normalizedComment);
        }
        finally
        {
            stepLock.Release();
        }
    }

    private static ApproveStepResult? ValidateStepForApproval(ApprovalStep? step, Guid reviewerUserId)
    {
        if (step is null)
        {
            return new ApproveStepResult
            {
                Outcome = ApproveStepOutcome.NotFound,
                Message = "Approval step was not found."
            };
        }

        if (step.ReviewerId != reviewerUserId)
        {
            return new ApproveStepResult
            {
                Outcome = ApproveStepOutcome.Forbidden,
                Message = "You are not assigned as the reviewer for this approval step."
            };
        }

        if (step.Status != ApprovalStepStatus.Pending)
        {
            return ConflictResult();
        }

        return null;
    }

    private static ApproveStepResult ConflictResult() => new()
    {
        Outcome = ApproveStepOutcome.Conflict,
        Message = "This approval step has already been processed and cannot be approved again."
    };

    private async Task<string> UpdateChecklistItemAndAuditAsync(
        ApprovalStep step,
        ApproveStepCommand command,
        string? normalizedComment,
        DateTime utcNow,
        CancellationToken ct)
    {
        var hasRemainingRequiredSteps = await _context.ApprovalSteps
            .AsNoTracking()
            .Where(s => s.CaseChecklistItemId == step.CaseChecklistItemId
                && s.Id != step.Id
                && (!step.DocumentVersionId.HasValue || s.DocumentVersionId == step.DocumentVersionId)
                && s.Status == ApprovalStepStatus.Pending)
            .AnyAsync(ct);

        var nextChecklistStatus = hasRemainingRequiredSteps
            ? OnboardingItemStatuses.InReview
            : OnboardingItemStatuses.Approved;

        if (step.CaseChecklistItem is not null)
        {
            step.CaseChecklistItem.Status = nextChecklistStatus;
            step.CaseChecklistItem.UpdatedAtUtc = utcNow;
        }

        var itemName = step.CaseChecklistItem?.DocumentName ?? "Checklist document";
        _context.AuditLogs.Add(new AuditEntry
        {
            Action = "DocumentApproved",
            ActorId = command.ReviewerUserId.ToString(),
            ActorName = command.ActorName,
            ActorEmail = command.ActorEmail,
            ActorRole = command.ActorRole,
            RelatedCaseId = step.OnboardingCaseId,
            TargetEntity = nameof(ApprovalStep),
            TargetId = step.Id.ToString(),
            Details = string.IsNullOrWhiteSpace(normalizedComment)
                ? $"Approved '{itemName}' (step {step.SequenceOrder}); checklist status is '{nextChecklistStatus}'."
                : $"Approved '{itemName}' (step {step.SequenceOrder}); checklist status is '{nextChecklistStatus}'. Comment: {normalizedComment}",
            TimestampUtc = utcNow
        });

        return nextChecklistStatus;
    }

    private static ApproveStepResult ApprovedResult(
        ApprovalStep step,
        string checklistItemStatus,
        Guid approvedByUserId,
        DateTime approvedAtUtc,
        string? comment)
    {
        return new ApproveStepResult
        {
            Outcome = ApproveStepOutcome.Approved,
            Message = "Document approved successfully!",
            Response = new ApproveStepResponseDto
            {
                ApprovalStepId = step.Id,
                ChecklistItemId = step.CaseChecklistItemId,
                OnboardingCaseId = step.OnboardingCaseId,
                StepStatus = nameof(ApprovalStepStatus.Approved),
                ChecklistItemStatus = checklistItemStatus,
                ApprovedByUserId = approvedByUserId,
                ApprovedAtUtc = approvedAtUtc,
                Comment = comment,
                Message = "Document approved successfully!"
            }
        };
    }
}
