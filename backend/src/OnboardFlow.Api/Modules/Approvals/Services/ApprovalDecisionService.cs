using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Validators;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Application service for reviewer approval/rejection decisions on assigned document review steps.
/// </summary>
public sealed class ApprovalDecisionService : IApprovalDecisionService
{
    private readonly AppDbContext _context;
    private readonly IValidator<RejectDocumentRequestDto> _rejectValidator;
    private readonly IValidator<ReturnForCorrectionRequestDto> _returnValidator;
    private readonly TimeProvider _timeProvider;

    public ApprovalDecisionService(
        AppDbContext context,
        IValidator<RejectDocumentRequestDto>? rejectValidator = null,
        TimeProvider? timeProvider = null,
        IValidator<ReturnForCorrectionRequestDto>? returnValidator = null)
    {
        _context = context;
        _rejectValidator = rejectValidator ?? new RejectDocumentRequestValidator();
        _returnValidator = returnValidator ?? new ReturnForCorrectionRequestValidator();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RejectDocumentResult> RejectDocumentAsync(
        Guid targetId,
        Guid reviewerUserId,
        string? reviewerName,
        string? reviewerEmail,
        string? reviewerRole,
        RejectDocumentRequestDto request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await _rejectValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .Select(e => e.ErrorMessage)
                .Distinct()
                .ToArray();

            return new RejectDocumentResult
            {
                Outcome = ApprovalDecisionOutcome.ValidationFailed,
                Message = errors.FirstOrDefault() ?? "A rejection comment is required.",
                Errors = errors
            };
        }

        var step = await ResolveStepAsync(targetId, request.ApprovalStepId, ct);
        if (step is null)
        {
            return new RejectDocumentResult
            {
                Outcome = ApprovalDecisionOutcome.NotFound,
                Message = "Document or review step was not found."
            };
        }

        if (step.ReviewerId != reviewerUserId)
        {
            return new RejectDocumentResult
            {
                Outcome = ApprovalDecisionOutcome.Forbidden,
                Message = "You do not have permission to reject this document. Only the assigned reviewer can reject."
            };
        }

        if (step.Status != ApprovalStepStatus.Pending)
        {
            return new RejectDocumentResult
            {
                Outcome = ApprovalDecisionOutcome.Conflict,
                Message = "This review step is no longer pending and cannot be rejected."
            };
        }

        var trimmedComment = request.RejectionComment!.Trim();
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var resolvedReviewerName = !string.IsNullOrWhiteSpace(step.Reviewer?.FullName)
            ? step.Reviewer.FullName
            : !string.IsNullOrWhiteSpace(reviewerName)
                ? reviewerName.Trim()
                : reviewerEmail ?? "Assigned reviewer";

        step.Status = ApprovalStepStatus.Rejected;
        step.DecisionComment = trimmedComment;
        step.ReviewedAtUtc = nowUtc;
        step.UpdatedAtUtc = nowUtc;

        if (step.CaseChecklistItem is not null)
        {
            step.CaseChecklistItem.Status = OnboardingItemStatuses.Rejected;
            step.CaseChecklistItem.UpdatedAtUtc = nowUtc;
        }

        var itemName = step.CaseChecklistItem?.DocumentName ?? "Document";
        var caseCode = step.OnboardingCase?.ReferenceCode ?? step.OnboardingCaseId.ToString();
        var documentRef = step.DocumentId ?? step.Id;

        _context.AuditLogs.Add(new AuditEntry
        {
            Action = "DocumentRejected",
            ActorId = reviewerUserId.ToString(),
            ActorName = resolvedReviewerName,
            ActorEmail = reviewerEmail ?? step.Reviewer?.Email,
            ActorRole = string.IsNullOrWhiteSpace(reviewerRole) ? AppRoles.Reviewer : reviewerRole,
            RelatedCaseId = step.OnboardingCaseId,
            TargetEntity = nameof(ApprovalStep),
            TargetId = documentRef.ToString(),
            Details = $"Document '{itemName}' (Case {caseCode}) was rejected by {resolvedReviewerName}. Comment: {trimmedComment}",
            TimestampUtc = nowUtc
        });

        await _context.SaveChangesAsync(ct);

        return new RejectDocumentResult
        {
            Outcome = ApprovalDecisionOutcome.Succeeded,
            Data = new RejectDocumentResponseDto
            {
                ApprovalStepId = step.Id,
                DocumentId = step.DocumentId,
                CaseId = step.OnboardingCaseId,
                ChecklistItemId = step.CaseChecklistItemId,
                StepStatus = step.Status.ToString(),
                ChecklistItemStatus = step.CaseChecklistItem?.Status ?? OnboardingItemStatuses.Rejected,
                RejectionComment = trimmedComment,
                RejectedById = reviewerUserId,
                RejectedByName = resolvedReviewerName,
                RejectedAtUtc = nowUtc
            }
        };
    }

    public async Task<ReturnForCorrectionResult> ReturnForCorrectionAsync(
        Guid targetId,
        Guid reviewerUserId,
        string? reviewerName,
        string? reviewerEmail,
        string? reviewerRole,
        ReturnForCorrectionRequestDto request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await _returnValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .Select(e => e.ErrorMessage)
                .Distinct()
                .ToArray();

            return new ReturnForCorrectionResult
            {
                Outcome = ApprovalDecisionOutcome.ValidationFailed,
                Message = errors.FirstOrDefault() ?? "A return-for-correction reason is required.",
                Errors = errors
            };
        }

        var step = await ResolveStepAsync(targetId, request.ApprovalStepId, ct);
        if (step is null)
        {
            return new ReturnForCorrectionResult
            {
                Outcome = ApprovalDecisionOutcome.NotFound,
                Message = "Document or review step was not found."
            };
        }

        if (step.ReviewerId != reviewerUserId)
        {
            return new ReturnForCorrectionResult
            {
                Outcome = ApprovalDecisionOutcome.Forbidden,
                Message = "Only the reviewer assigned to this document can return it for correction."
            };
        }

        if (step.Status != ApprovalStepStatus.Pending)
        {
            return new ReturnForCorrectionResult
            {
                Outcome = ApprovalDecisionOutcome.Conflict,
                Message = "This review step is no longer pending and cannot be returned for correction."
            };
        }

        if (step.CaseChecklistItem is null)
        {
            return new ReturnForCorrectionResult
            {
                Outcome = ApprovalDecisionOutcome.NotFound,
                Message = "The checklist item for this review step could not be found."
            };
        }

        var reason = request.Reason!.Trim();
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var resolvedReviewerName = !string.IsNullOrWhiteSpace(step.Reviewer?.FullName)
            ? step.Reviewer.FullName
            : !string.IsNullOrWhiteSpace(reviewerName)
                ? reviewerName.Trim()
                : reviewerEmail ?? "Assigned reviewer";
        var itemName = step.CaseChecklistItem.DocumentName;
        var caseCode = step.OnboardingCase?.ReferenceCode ?? step.OnboardingCaseId.ToString();
        var documentRef = step.DocumentId ?? step.Id;

        var persisted = await PersistDecisionAsync(
            step,
            OnboardingItemStatuses.NeedsCorrection,
            reason,
            new AuditEntry
            {
                Action = "DocumentReturnedForCorrection",
                ActorId = reviewerUserId.ToString(),
                ActorName = resolvedReviewerName,
                ActorEmail = reviewerEmail ?? step.Reviewer?.Email,
                ActorRole = string.IsNullOrWhiteSpace(reviewerRole) ? AppRoles.Reviewer : reviewerRole,
                RelatedCaseId = step.OnboardingCaseId,
                TargetEntity = nameof(ApprovalStep),
                TargetId = documentRef.ToString(),
                Details = $"Document '{itemName}' (Case {caseCode}) was returned for correction by {resolvedReviewerName}. Reason: {reason}",
                TimestampUtc = nowUtc
            },
            nowUtc,
            ct);

        if (!persisted)
        {
            return new ReturnForCorrectionResult
            {
                Outcome = ApprovalDecisionOutcome.Conflict,
                Message = "This review step has already been processed and cannot be returned for correction."
            };
        }

        return new ReturnForCorrectionResult
        {
            Outcome = ApprovalDecisionOutcome.Succeeded,
            Data = new ReturnForCorrectionResponseDto
            {
                ApprovalStepId = step.Id,
                DocumentId = step.DocumentId,
                CaseId = step.OnboardingCaseId,
                ChecklistItemId = step.CaseChecklistItemId,
                StepStatus = ApprovalStepStatus.Rejected.ToString(),
                ChecklistItemStatus = OnboardingItemStatuses.NeedsCorrection,
                Reason = reason,
                ReturnedById = reviewerUserId,
                ReturnedByName = resolvedReviewerName,
                ReturnedAtUtc = nowUtc
            }
        };
    }

    private async Task<bool> PersistDecisionAsync(
        ApprovalStep step,
        string checklistItemStatus,
        string comment,
        AuditEntry auditEntry,
        DateTime nowUtc,
        CancellationToken ct)
    {
        if (_context.Database.IsRelational())
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            var updatedStepCount = await _context.ApprovalSteps
                .Where(s => s.Id == step.Id && s.Status == ApprovalStepStatus.Pending)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(s => s.Status, ApprovalStepStatus.Rejected)
                        .SetProperty(s => s.DecisionComment, comment)
                        .SetProperty(s => s.ReviewedAtUtc, nowUtc)
                        .SetProperty(s => s.UpdatedAtUtc, nowUtc),
                    ct);

            if (updatedStepCount != 1)
            {
                await transaction.RollbackAsync(ct);
                return false;
            }

            var updatedItemCount = await _context.OnboardingCaseItems
                .Where(i => i.Id == step.CaseChecklistItemId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(i => i.Status, checklistItemStatus)
                        .SetProperty(i => i.UpdatedAtUtc, nowUtc),
                    ct);

            if (updatedItemCount != 1)
            {
                await transaction.RollbackAsync(ct);
                return false;
            }

            _context.AuditLogs.Add(auditEntry);
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }

        var trackedStep = await _context.ApprovalSteps
            .Include(s => s.CaseChecklistItem)
            .FirstOrDefaultAsync(s => s.Id == step.Id && s.Status == ApprovalStepStatus.Pending, ct);
        if (trackedStep?.CaseChecklistItem is null)
        {
            return false;
        }

        trackedStep.Status = ApprovalStepStatus.Rejected;
        trackedStep.DecisionComment = comment;
        trackedStep.ReviewedAtUtc = nowUtc;
        trackedStep.UpdatedAtUtc = nowUtc;
        trackedStep.CaseChecklistItem.Status = checklistItemStatus;
        trackedStep.CaseChecklistItem.UpdatedAtUtc = nowUtc;
        _context.AuditLogs.Add(auditEntry);
        await _context.SaveChangesAsync(ct);
        return true;
    }

    private async Task<ApprovalStep?> ResolveStepAsync(
        Guid targetId,
        Guid? explicitApprovalStepId,
        CancellationToken ct)
    {
        var query = _context.ApprovalSteps
            .Include(s => s.CaseChecklistItem)
            .Include(s => s.OnboardingCase)
            .Include(s => s.Reviewer);

        if (explicitApprovalStepId.HasValue && explicitApprovalStepId.Value != Guid.Empty)
        {
            var matched = await query.FirstOrDefaultAsync(s => s.Id == explicitApprovalStepId.Value, ct);
            if (matched is null)
            {
                return null;
            }

            var matchesTarget = matched.Id == targetId ||
                (matched.DocumentId.HasValue && matched.DocumentId.Value == targetId);

            return matchesTarget ? matched : null;
        }

        var byStepId = await query.FirstOrDefaultAsync(s => s.Id == targetId, ct);
        if (byStepId is not null)
        {
            return byStepId;
        }

        return await query
            .Where(s => s.DocumentId == targetId)
            .OrderByDescending(s => s.Status == ApprovalStepStatus.Pending)
            .ThenBy(s => s.SequenceOrder)
            .ThenByDescending(s => s.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
    }
}
