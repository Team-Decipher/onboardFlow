using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Repositories;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Tier 2 business logic service for US-33: Reassign Reviewer.
/// </summary>
public sealed class ApprovalReassignmentService : IApprovalReassignmentService
{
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
        "Missing",
        "Needs correction",
        "NeedsCorrection",
        "Skipped",
        "Reassigned"
    };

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

    public async Task<ReassignReviewerResult> ReassignReviewerAsync(
        ReassignReviewerCommand command,
        CancellationToken ct = default)
    {
        if (command.NewReviewerId == Guid.Empty)
        {
            return new ReassignReviewerResult
            {
                Outcome = ReassignReviewerOutcome.ValidationFailed,
                Message = "A replacement reviewer must be selected."
            };
        }

        var step = await _repository.GetApprovalStepWithDetailsAsync(command.ApprovalStepId, ct);
        if (step is null)
        {
            return new ReassignReviewerResult
            {
                Outcome = ReassignReviewerOutcome.NotFound,
                Message = $"Approval step '{command.ApprovalStepId}' was not found."
            };
        }

        if (!IsReassignableStep(step))
        {
            return new ReassignReviewerResult
            {
                Outcome = ReassignReviewerOutcome.Conflict,
                Message = $"Only Pending approval steps can be reassigned. Current status is '{step.Status}'."
            };
        }

        var newReviewer = await _repository.GetUserByIdAsync(command.NewReviewerId, ct);
        if (newReviewer is null)
        {
            return new ReassignReviewerResult
            {
                Outcome = ReassignReviewerOutcome.ValidationFailed,
                Message = "Selected reviewer does not exist."
            };
        }

        if (!newReviewer.IsActive)
        {
            return new ReassignReviewerResult
            {
                Outcome = ReassignReviewerOutcome.ValidationFailed,
                Message = $"Selected reviewer '{newReviewer.FullName}' is inactive and cannot be assigned."
            };
        }

        if (!string.Equals(newReviewer.Role, AppRoles.Reviewer, StringComparison.OrdinalIgnoreCase))
        {
            return new ReassignReviewerResult
            {
                Outcome = ReassignReviewerOutcome.ValidationFailed,
                Message = $"Selected user '{newReviewer.FullName}' is not a Reviewer."
            };
        }

        if (newReviewer.Id == step.ReviewerId)
        {
            return new ReassignReviewerResult
            {
                Outcome = ReassignReviewerOutcome.ValidationFailed,
                Message = $"'{newReviewer.FullName}' is already assigned to this review step."
            };
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var previousReviewerId = step.ReviewerId;
        var previousReviewerName = step.Reviewer?.FullName ?? "Unassigned";

        step.ReviewerId = newReviewer.Id;
        step.UpdatedAtUtc = utcNow;

        if (step.CaseChecklistItem is not null)
        {
            step.CaseChecklistItem.AssignedReviewerId = newReviewer.Id;
            step.CaseChecklistItem.ReviewerName = newReviewer.FullName;
            step.CaseChecklistItem.UpdatedAtUtc = utcNow;
        }

        var documentName = step.CaseChecklistItem?.DocumentName ?? "Document review";
        var actorDisplay = command.ActorName ?? command.ActorEmail ?? "System";

        await _repository.AddAuditEntryAsync(new AuditEntry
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

        await _repository.SaveChangesAsync(ct);

        return new ReassignReviewerResult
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
}
