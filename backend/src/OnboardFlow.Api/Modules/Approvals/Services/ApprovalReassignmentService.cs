using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Repositories;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Tier 2 business logic service for US-33: Reassign Reviewer.
/// </summary>
public sealed class ApprovalReassignmentService : IApprovalReassignmentService
{
    private static readonly HashSet<string> ReassignablePendingStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Pending",
        "Pending review",
        "PendingReview",
        "In review",
        "InReview",
        "Overdue"
    };

    private static readonly HashSet<string> NonPendingFinalizedStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Approved",
        "Rejected",
        "Completed",
        "Complete",
        OnboardingItemStatuses.Missing,
        OnboardingItemStatuses.NotUploaded,
        "Needs correction",
        "NeedsCorrection",
        "Skipped",
        "Reassigned"
    };

    private readonly IApprovalReassignmentRepository _repository;
    private readonly TimeProvider _timeProvider;

    public ApprovalReassignmentService(
        IApprovalReassignmentRepository repository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<IReadOnlyList<ActiveReviewerOptionDto>> GetActiveReviewersAsync(CancellationToken ct = default)
    {
        var reviewers = await _repository.GetActiveReviewersAsync(ct);
        return reviewers.Select(u => new ActiveReviewerOptionDto
        {
            Id = u.Id,
            FullName = u.FullName,
            Email = u.Email,
            Role = u.Role
        }).ToList();
    }

    public async Task<ReassignReviewerResult> ReassignReviewerAsync(
        ReassignReviewerCommand command,
        CancellationToken ct = default)
    {
        if (command.NewReviewerId == Guid.Empty)
        {
            return ValidationFailed("A replacement reviewer must be selected.");
        }

        if (_repository.IsRelationalDatabase)
        {
            return await ReassignRelationalAsync(command, ct);
        }

        return await ReassignNonRelationalAsync(command, ct);
    }

    private async Task<ReassignReviewerResult> ReassignRelationalAsync(
        ReassignReviewerCommand command,
        CancellationToken ct)
    {
        await using var transaction = await _repository.BeginTransactionAsync(ct);

        var step = await _repository.GetApprovalStepWithDetailsAsync(command.ApprovalStepId, ct);
        var newReviewer = await _repository.GetUserByIdAsync(command.NewReviewerId, ct);

        var validationFailure = ValidateReassignment(step, newReviewer, command.ApprovalStepId);
        if (validationFailure is not null)
        {
            await transaction.RollbackAsync(ct);
            return validationFailure;
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var previousReviewerId = step!.ReviewerId;
        var previousReviewerName = step.Reviewer?.FullName ?? "Unassigned";

        var updated = await _repository.TryConditionalReassignStepAsync(
            step.Id,
            previousReviewerId,
            newReviewer!.Id,
            utcNow,
            ct,
            expectedRowVersion: step.RowVersion);

        if (!updated)
        {
            await transaction.RollbackAsync(ct);
            return ConflictResult("This approval step was modified or reassigned concurrently. Please refresh and try again.");
        }

        if (step.CaseChecklistItem is not null)
        {
            await _repository.UpdateChecklistItemReviewerAsync(
                step.CaseChecklistItem.Id,
                newReviewer.Id,
                newReviewer.FullName,
                utcNow,
                ct);
        }

        await AddReassignmentAuditAsync(step, previousReviewerName, newReviewer, command, utcNow, ct);
        await _repository.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return SucceededResult(step, previousReviewerId, previousReviewerName, newReviewer, utcNow);
    }

    private async Task<ReassignReviewerResult> ReassignNonRelationalAsync(
        ReassignReviewerCommand command,
        CancellationToken ct)
    {
        var stepLock = ApprovalStepLocks.GetLock(command.ApprovalStepId);
        await stepLock.WaitAsync(ct);
        try
        {
            var step = await _repository.GetApprovalStepWithDetailsAsync(command.ApprovalStepId, ct);
            var newReviewer = await _repository.GetUserByIdAsync(command.NewReviewerId, ct);

            var validationFailure = ValidateReassignment(step, newReviewer, command.ApprovalStepId);
            if (validationFailure is not null)
            {
                return validationFailure;
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var previousReviewerId = step!.ReviewerId;
            var previousReviewerName = step.Reviewer?.FullName ?? "Unassigned";

            step.ReviewerId = newReviewer!.Id;
            step.UpdatedAtUtc = utcNow;
            step.RowVersion = Guid.NewGuid();

            if (step.CaseChecklistItem is not null)
            {
                step.CaseChecklistItem.AssignedReviewerId = newReviewer.Id;
                step.CaseChecklistItem.ReviewerName = newReviewer.FullName;
                step.CaseChecklistItem.UpdatedAtUtc = utcNow;
            }

            await AddReassignmentAuditAsync(step, previousReviewerName, newReviewer, command, utcNow, ct);
            await _repository.SaveChangesAsync(ct);

            return SucceededResult(step, previousReviewerId, previousReviewerName, newReviewer, utcNow);
        }
        finally
        {
            stepLock.Release();
        }
    }

    private static ReassignReviewerResult? ValidateReassignment(
        ApprovalStep? step,
        User? newReviewer,
        Guid approvalStepId)
    {
        if (step is null)
        {
            return new ReassignReviewerResult
            {
                Outcome = ReassignReviewerOutcome.NotFound,
                Message = $"Approval step '{approvalStepId}' was not found."
            };
        }

        if (!IsReassignableStep(step))
        {
            return ConflictResult($"Only Pending approval steps can be reassigned. Current status is '{step.Status}'.");
        }

        if (newReviewer is null)
        {
            return ValidationFailed("Selected reviewer does not exist.");
        }

        if (!newReviewer.IsActive)
        {
            return ValidationFailed($"Selected reviewer '{newReviewer.FullName}' is inactive and cannot be assigned.");
        }

        if (!string.Equals(newReviewer.Role, AppRoles.Reviewer, StringComparison.OrdinalIgnoreCase))
        {
            return ValidationFailed($"Selected user '{newReviewer.FullName}' is not a Reviewer.");
        }

        if (newReviewer.Id == step.ReviewerId)
        {
            return ValidationFailed($"'{newReviewer.FullName}' is already assigned to this review step.");
        }

        return null;
    }

    private static bool IsReassignableStep(ApprovalStep step)
    {
        if (!ReassignablePendingStatuses.Contains(step.Status.ToString()))
        {
            return false;
        }

        if (step.CaseChecklistItem is not null &&
            !string.IsNullOrWhiteSpace(step.CaseChecklistItem.Status) &&
            NonPendingFinalizedStatuses.Contains(step.CaseChecklistItem.Status.Trim()))
        {
            return false;
        }

        return true;
    }

    private Task AddReassignmentAuditAsync(
        ApprovalStep step,
        string previousReviewerName,
        User newReviewer,
        ReassignReviewerCommand command,
        DateTime utcNow,
        CancellationToken ct)
    {
        var documentName = step.CaseChecklistItem?.DocumentName ?? "Document review";
        var actorDisplay = command.ActorName ?? command.ActorEmail ?? "System";

        return _repository.AddAuditEntryAsync(new AuditEntry
        {
            Action = "REVIEWER_REASSIGNED",
            ActorId = command.ActorUserId?.ToString(),
            ActorName = actorDisplay,
            ActorEmail = command.ActorEmail,
            ActorRole = command.ActorRole,
            RelatedCaseId = step.OnboardingCaseId,
            TargetEntity = "ApprovalStep",
            TargetId = step.Id.ToString(),
            Details = $"Reassigned {documentName} review from {previousReviewerName} to {newReviewer.FullName}.",
            TimestampUtc = utcNow
        }, ct);
    }

    private static ReassignReviewerResult ValidationFailed(string message) => new()
    {
        Outcome = ReassignReviewerOutcome.ValidationFailed,
        Message = message
    };

    private static ReassignReviewerResult ConflictResult(string message) => new()
    {
        Outcome = ReassignReviewerOutcome.Conflict,
        Message = message
    };

    private static ReassignReviewerResult SucceededResult(
        ApprovalStep step,
        Guid previousReviewerId,
        string previousReviewerName,
        User newReviewer,
        DateTime utcNow) => new()
    {
        Outcome = ReassignReviewerOutcome.Succeeded,
        Message = $"Review step reassigned from {previousReviewerName} to {newReviewer.FullName}.",
        Response = new ReassignReviewerResponseDto
        {
            ApprovalStepId = step.Id,
            OnboardingCaseId = step.OnboardingCaseId,
            CaseChecklistItemId = step.CaseChecklistItemId,
            PreviousReviewerId = previousReviewerId,
            PreviousReviewerName = previousReviewerName,
            NewReviewerId = newReviewer.Id,
            NewReviewerName = newReviewer.FullName,
            Status = step.Status.ToString(),
            ReassignedAtUtc = utcNow
        }
    };
}
