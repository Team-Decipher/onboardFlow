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
    private readonly IValidator<RejectApprovalStepRequestDto> _rejectStepValidator;
    private readonly TimeProvider _timeProvider;

    public ApprovalDecisionService(
        AppDbContext context,
        IValidator<RejectDocumentRequestDto>? rejectValidator = null,
        TimeProvider? timeProvider = null,
        IValidator<ReturnForCorrectionRequestDto>? returnValidator = null,
        IValidator<RejectApprovalStepRequestDto>? rejectStepValidator = null)
    {
        _context = context;
        _rejectValidator = rejectValidator ?? new RejectDocumentRequestValidator();
        _returnValidator = returnValidator ?? new ReturnForCorrectionRequestValidator();
        _rejectStepValidator = rejectStepValidator ?? new RejectApprovalStepRequestValidator();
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

        var itemName = step.CaseChecklistItem?.DocumentName ?? "Document";
        var caseCode = step.OnboardingCase?.ReferenceCode ?? step.OnboardingCaseId.ToString();
        var documentRef = step.DocumentId ?? step.Id;

        var persisted = await PersistDecisionAsync(
            step,
            OnboardingItemStatuses.Rejected,
            trimmedComment,
            reviewerUserId,
            new AuditEntry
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
            },
            nowUtc,
            ct,
            requireChecklistItem: false);

        if (!persisted)
        {
            return new RejectDocumentResult
            {
                Outcome = ApprovalDecisionOutcome.Conflict,
                Message = "This review step is no longer pending or was reassigned to another reviewer."
            };
        }

        return new RejectDocumentResult
        {
            Outcome = ApprovalDecisionOutcome.Succeeded,
            Data = new RejectDocumentResponseDto
            {
                ApprovalStepId = step.Id,
                DocumentId = step.DocumentId,
                CaseId = step.OnboardingCaseId,
                ChecklistItemId = step.CaseChecklistItemId,
                StepStatus = ApprovalStepStatus.Rejected.ToString(),
                ChecklistItemStatus = OnboardingItemStatuses.Rejected,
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
            reviewerUserId,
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

    public async Task<RejectApprovalStepResult> RejectStepAsync(
        Guid approvalStepId,
        Guid reviewerUserId,
        string? reviewerName,
        string? reviewerEmail,
        string? reviewerRole,
        RejectApprovalStepRequestDto request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await _rejectStepValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .Select(e => e.ErrorMessage)
                .Distinct()
                .ToArray();

            return new RejectApprovalStepResult
            {
                Outcome = ApprovalDecisionOutcome.ValidationFailed,
                Message = errors.FirstOrDefault() ?? "A rejection reason is required.",
                Errors = errors
            };
        }

        var reason = request.ResolveReason();
        var fullComment = request.ResolveFullComment();
        var normalizedAdditionalComment = string.IsNullOrWhiteSpace(request.Comment)
            ? null
            : request.Comment.Trim();

        if (_context.Database.IsRelational())
        {
            return await RejectStepRelationalAsync(
                approvalStepId,
                reviewerUserId,
                reviewerName,
                reviewerEmail,
                reviewerRole,
                reason,
                fullComment,
                normalizedAdditionalComment,
                ct);
        }

        var stepLock = ApprovalStepLocks.GetLock(approvalStepId);
        await stepLock.WaitAsync(ct);

        try
        {
            var step = await _context.ApprovalSteps
                .Include(s => s.CaseChecklistItem)
                .Include(s => s.OnboardingCase)
                .Include(s => s.Reviewer)
                .FirstOrDefaultAsync(s => s.Id == approvalStepId, ct);

            var precheckFailure = ValidateSequentialStepForRejection(step, reviewerUserId);
            if (precheckFailure is not null)
            {
                return precheckFailure;
            }

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            var resolvedReviewerName = ResolveReviewerDisplayName(step!, reviewerName, reviewerEmail);

            step!.Status = ApprovalStepStatus.Rejected;
            step.DecisionComment = fullComment;
            step.ReviewedAtUtc = nowUtc;
            step.UpdatedAtUtc = nowUtc;
            step.RowVersion = Guid.NewGuid();

            if (step.CaseChecklistItem is not null)
            {
                step.CaseChecklistItem.Status = OnboardingItemStatuses.NeedsCorrection;
                step.CaseChecklistItem.UpdatedAtUtc = nowUtc;
            }

            AddRejectionActionAndAudit(
                step,
                reviewerUserId,
                resolvedReviewerName,
                reviewerEmail,
                reviewerRole,
                reason,
                fullComment,
                nowUtc);

            await _context.SaveChangesAsync(ct);

            return SucceededSequentialRejectResult(
                step,
                reviewerUserId,
                resolvedReviewerName,
                reason,
                normalizedAdditionalComment,
                nowUtc);
        }
        finally
        {
            stepLock.Release();
        }
    }

    private async Task<RejectApprovalStepResult> RejectStepRelationalAsync(
        Guid approvalStepId,
        Guid reviewerUserId,
        string? reviewerName,
        string? reviewerEmail,
        string? reviewerRole,
        string reason,
        string fullComment,
        string? normalizedAdditionalComment,
        CancellationToken ct)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);

        var step = await _context.ApprovalSteps
            .Include(s => s.CaseChecklistItem)
            .Include(s => s.OnboardingCase)
            .Include(s => s.Reviewer)
            .FirstOrDefaultAsync(s => s.Id == approvalStepId, ct);

        var precheckFailure = ValidateSequentialStepForRejection(step, reviewerUserId);
        if (precheckFailure is not null)
        {
            return precheckFailure;
        }

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var expectedRowVersion = step!.RowVersion;
        var newRowVersion = Guid.NewGuid();

        var affectedRows = await _context.ApprovalSteps
            .Where(s => s.Id == step.Id
                && s.Status == ApprovalStepStatus.Pending
                && s.ReviewerId == reviewerUserId
                && s.RowVersion == expectedRowVersion)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.Status, ApprovalStepStatus.Rejected)
                .SetProperty(s => s.DecisionComment, fullComment)
                .SetProperty(s => s.ReviewedAtUtc, nowUtc)
                .SetProperty(s => s.UpdatedAtUtc, nowUtc)
                .SetProperty(s => s.RowVersion, newRowVersion), ct);

        if (affectedRows != 1)
        {
            await transaction.RollbackAsync(ct);
            return SequentialRejectConflictResult();
        }

        if (step.CaseChecklistItem is not null)
        {
            step.CaseChecklistItem.Status = OnboardingItemStatuses.NeedsCorrection;
            step.CaseChecklistItem.UpdatedAtUtc = nowUtc;
        }

        var resolvedReviewerName = ResolveReviewerDisplayName(step, reviewerName, reviewerEmail);
        AddRejectionActionAndAudit(
            step,
            reviewerUserId,
            resolvedReviewerName,
            reviewerEmail,
            reviewerRole,
            reason,
            fullComment,
            nowUtc);

        try
        {
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            return SequentialRejectConflictResult();
        }

        return SucceededSequentialRejectResult(
            step,
            reviewerUserId,
            resolvedReviewerName,
            reason,
            normalizedAdditionalComment,
            nowUtc);
    }

    private static RejectApprovalStepResult? ValidateSequentialStepForRejection(
        ApprovalStep? step,
        Guid reviewerUserId)
    {
        if (step is null)
        {
            return new RejectApprovalStepResult
            {
                Outcome = ApprovalDecisionOutcome.NotFound,
                Message = "Approval step was not found."
            };
        }

        if (step.ReviewerId != reviewerUserId)
        {
            return new RejectApprovalStepResult
            {
                Outcome = ApprovalDecisionOutcome.Forbidden,
                Message = "You do not have permission to reject this approval step. Only the assigned reviewer can reject."
            };
        }

        if (step.Status != ApprovalStepStatus.Pending)
        {
            return SequentialRejectConflictResult();
        }

        if (step.CaseChecklistItem is null)
        {
            return new RejectApprovalStepResult
            {
                Outcome = ApprovalDecisionOutcome.NotFound,
                Message = "The checklist item for this review step could not be found."
            };
        }

        return null;
    }

    private static RejectApprovalStepResult SequentialRejectConflictResult() => new()
    {
        Outcome = ApprovalDecisionOutcome.Conflict,
        Message = "This review step is no longer pending (already decided, rejected, or cancelled). Refresh your queue."
    };

    private static string ResolveReviewerDisplayName(
        ApprovalStep step,
        string? reviewerName,
        string? reviewerEmail) =>
        !string.IsNullOrWhiteSpace(step.Reviewer?.FullName)
            ? step.Reviewer.FullName
            : !string.IsNullOrWhiteSpace(reviewerName)
                ? reviewerName.Trim()
                : reviewerEmail ?? "Assigned reviewer";

    private void AddRejectionActionAndAudit(
        ApprovalStep step,
        Guid reviewerUserId,
        string resolvedReviewerName,
        string? reviewerEmail,
        string? reviewerRole,
        string reason,
        string fullComment,
        DateTime nowUtc)
    {
        _context.ApprovalActions.Add(new ApprovalAction
        {
            Id = Guid.NewGuid(),
            ApprovalStepId = step.Id,
            DocumentVersionId = step.DocumentVersionId,
            DecidedByUserId = reviewerUserId,
            Decision = ApprovalActionDecision.Rejected,
            Comment = fullComment,
            DecidedAtUtc = nowUtc
        });

        var itemName = step.CaseChecklistItem?.DocumentName ?? "Document";
        var caseCode = step.OnboardingCase?.ReferenceCode ?? step.OnboardingCaseId.ToString();
        var stepDesc = !string.IsNullOrWhiteSpace(step.StepName)
            ? $"{step.StepName} (Step {step.SequenceOrder})"
            : $"Step {step.SequenceOrder}";

        _context.AuditLogs.Add(new AuditEntry
        {
            Id = Guid.NewGuid(),
            Action = "Document rejected",
            ActorId = reviewerUserId.ToString(),
            ActorName = resolvedReviewerName,
            ActorEmail = reviewerEmail ?? step.Reviewer?.Email,
            ActorRole = string.IsNullOrWhiteSpace(reviewerRole) ? AppRoles.Reviewer : reviewerRole,
            RelatedCaseId = step.OnboardingCaseId,
            TargetEntity = nameof(ApprovalStep),
            TargetId = step.Id.ToString(),
            Details = $"Document '{itemName}' (Case {caseCode}, {stepDesc}) was rejected by {resolvedReviewerName}. Reason: {reason}",
            TimestampUtc = nowUtc
        });
    }

    private static RejectApprovalStepResult SucceededSequentialRejectResult(
        ApprovalStep step,
        Guid reviewerUserId,
        string resolvedReviewerName,
        string reason,
        string? comment,
        DateTime nowUtc) => new()
        {
            Outcome = ApprovalDecisionOutcome.Succeeded,
            Data = new RejectApprovalStepResponseDto
            {
                ApprovalStepId = step.Id,
                DocumentId = step.DocumentId,
                DocumentVersionId = step.DocumentVersionId,
                CaseId = step.OnboardingCaseId,
                ChecklistItemId = step.CaseChecklistItemId,
                StepStatus = nameof(ApprovalStepStatus.Rejected),
                ItemStatus = OnboardingItemStatuses.NeedsCorrection,
                ChecklistItemStatus = OnboardingItemStatuses.NeedsCorrection,
                StoppedAtStep = step.SequenceOrder,
                Reason = reason,
                Comment = comment,
                RejectedById = reviewerUserId,
                RejectedByName = resolvedReviewerName,
                RejectedAtUtc = nowUtc
            }
        };

    private async Task<bool> PersistDecisionAsync(
        ApprovalStep step,
        string checklistItemStatus,
        string comment,
        Guid reviewerUserId,
        AuditEntry auditEntry,
        DateTime nowUtc,
        CancellationToken ct,
        bool requireChecklistItem = true)
    {
        var actionEntry = new ApprovalAction
        {
            Id = Guid.NewGuid(),
            ApprovalStepId = step.Id,
            DocumentVersionId = step.DocumentVersionId,
            DecidedByUserId = reviewerUserId,
            Decision = ApprovalActionDecision.Rejected,
            Comment = comment,
            DecidedAtUtc = nowUtc
        };

        var expectedRowVersion = step.RowVersion;
        var newRowVersion = Guid.NewGuid();

        if (_context.Database.IsRelational())
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            var updatedStepCount = await _context.ApprovalSteps
                .Where(s => s.Id == step.Id
                    && s.Status == ApprovalStepStatus.Pending
                    && s.ReviewerId == reviewerUserId
                    && s.RowVersion == expectedRowVersion)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(s => s.Status, ApprovalStepStatus.Rejected)
                        .SetProperty(s => s.DecisionComment, comment)
                        .SetProperty(s => s.ReviewedAtUtc, nowUtc)
                        .SetProperty(s => s.UpdatedAtUtc, nowUtc)
                        .SetProperty(s => s.RowVersion, newRowVersion),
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

            if (requireChecklistItem && updatedItemCount != 1)
            {
                await transaction.RollbackAsync(ct);
                return false;
            }

            _context.ApprovalActions.Add(actionEntry);
            _context.AuditLogs.Add(auditEntry);
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }

        var stepLock = ApprovalStepLocks.GetLock(step.Id);
        await stepLock.WaitAsync(ct);
        try
        {
            var trackedStep = await _context.ApprovalSteps
                .Include(s => s.CaseChecklistItem)
                .FirstOrDefaultAsync(
                    s => s.Id == step.Id
                        && s.Status == ApprovalStepStatus.Pending
                        && s.ReviewerId == reviewerUserId
                        && s.RowVersion == expectedRowVersion,
                    ct);
            if (trackedStep is null || (requireChecklistItem && trackedStep.CaseChecklistItem is null))
            {
                return false;
            }

            trackedStep.Status = ApprovalStepStatus.Rejected;
            trackedStep.DecisionComment = comment;
            trackedStep.ReviewedAtUtc = nowUtc;
            trackedStep.UpdatedAtUtc = nowUtc;
            trackedStep.RowVersion = newRowVersion;
            if (trackedStep.CaseChecklistItem is not null)
            {
                trackedStep.CaseChecklistItem.Status = checklistItemStatus;
                trackedStep.CaseChecklistItem.UpdatedAtUtc = nowUtc;
            }
            _context.ApprovalActions.Add(actionEntry);
            _context.AuditLogs.Add(auditEntry);
            await _context.SaveChangesAsync(ct);
            return true;
        }
        finally
        {
            stepLock.Release();
        }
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
