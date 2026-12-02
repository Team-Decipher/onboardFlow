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
    private readonly TimeProvider _timeProvider;

    public ApprovalDecisionService(
        AppDbContext context,
        IValidator<RejectDocumentRequestDto>? rejectValidator = null,
        TimeProvider? timeProvider = null)
    {
        _context = context;
        _rejectValidator = rejectValidator ?? new RejectDocumentRequestValidator();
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
