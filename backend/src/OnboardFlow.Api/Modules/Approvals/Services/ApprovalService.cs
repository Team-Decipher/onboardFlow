using System;
using System.Collections.Generic;
using System.Globalization;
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
/// Tier 2 business logic service for US-28 &amp; US-32 sequential approval decisions.
/// </summary>
public sealed class ApprovalService : IApprovalService
{
    private sealed record ApprovalOutcomeEffects(
        string ChecklistItemStatus,
        bool IsFinalApproval,
        bool CaseCompleted,
        int CaseCompletionPercentage,
        NextApprovalStepDto? NextStep);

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

        var step = await LoadStepForDecisionAsync(command.ApprovalStepId, ct);

        var validationFailure = ValidateStepForApproval(step, command.ReviewerUserId);
        if (validationFailure is not null)
        {
            return validationFailure;
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var expectedRowVersion = step!.RowVersion;
        var newRowVersion = Guid.NewGuid();

        // Atomic conditional update ensures concurrent decisions or reviewer reassignments cannot both commit.
        var affectedRows = await _context.ApprovalSteps
            .Where(s => s.Id == command.ApprovalStepId
                && s.Status == ApprovalStepStatus.Pending
                && s.ReviewerId == command.ReviewerUserId
                && s.RowVersion == expectedRowVersion)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.Status, ApprovalStepStatus.Approved)
                .SetProperty(s => s.ApprovedByUserId, command.ReviewerUserId)
                .SetProperty(s => s.ReviewedAtUtc, utcNow)
                .SetProperty(s => s.UpdatedAtUtc, utcNow)
                .SetProperty(s => s.DecisionComment, normalizedComment)
                .SetProperty(s => s.RowVersion, newRowVersion), ct);

        if (affectedRows == 0)
        {
            await transaction.RollbackAsync(ct);
            return ConflictResult();
        }

        var effects = await ApplyApprovalOutcomeAsync(
            step,
            command,
            normalizedComment,
            utcNow,
            ct);

        try
        {
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            return ConflictResult();
        }

        return ApprovedResult(step, effects, command.ReviewerUserId, utcNow, normalizedComment);
    }

    private async Task<ApproveStepResult> ApproveInMemoryAsync(
        ApproveStepCommand command,
        string? normalizedComment,
        CancellationToken ct)
    {
        var stepLock = ApprovalStepLocks.GetLock(command.ApprovalStepId);
        await stepLock.WaitAsync(ct);

        SemaphoreSlim? caseLock = null;
        try
        {
            var step = await LoadStepForDecisionAsync(command.ApprovalStepId, ct);

            var validationFailure = ValidateStepForApproval(step, command.ReviewerUserId);
            if (validationFailure is not null)
            {
                return validationFailure;
            }

            // Serialize per-case completion checks in InMemory mode after acquiring stepLock.
            caseLock = ApprovalStepLocks.GetCaseLock(step!.OnboardingCaseId);
            await caseLock.WaitAsync(ct);

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            step.Status = ApprovalStepStatus.Approved;
            step.ApprovedByUserId = command.ReviewerUserId;
            step.ReviewedAtUtc = utcNow;
            step.UpdatedAtUtc = utcNow;
            step.DecisionComment = normalizedComment;
            step.RowVersion = Guid.NewGuid();

            var effects = await ApplyApprovalOutcomeAsync(
                step,
                command,
                normalizedComment,
                utcNow,
                ct);

            await _context.SaveChangesAsync(ct);

            return ApprovedResult(step, effects, command.ReviewerUserId, utcNow, normalizedComment);
        }
        finally
        {
            caseLock?.Release();
            stepLock.Release();
        }
    }

    private Task<ApprovalStep?> LoadStepForDecisionAsync(Guid stepId, CancellationToken ct) =>
        _context.ApprovalSteps
            .Include(s => s.CaseChecklistItem)
            .Include(s => s.OnboardingCase)
                .ThenInclude(c => c!.Items)
            .Include(s => s.Reviewer)
            .FirstOrDefaultAsync(s => s.Id == stepId, ct);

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
        Message = "This approval step is no longer pending (already decided, rejected, or cancelled). Refresh your queue."
    };

    private async Task<ApprovalOutcomeEffects> ApplyApprovalOutcomeAsync(
        ApprovalStep step,
        ApproveStepCommand command,
        string? normalizedComment,
        DateTime utcNow,
        CancellationToken ct)
    {
        _context.ApprovalActions.Add(new ApprovalAction
        {
            Id = Guid.NewGuid(),
            ApprovalStepId = step.Id,
            DocumentVersionId = step.DocumentVersionId,
            DecidedByUserId = command.ReviewerUserId,
            Decision = ApprovalActionDecision.Approved,
            Comment = normalizedComment,
            DecidedAtUtc = utcNow
        });

        var (resolvedStages, isFromPinnedRun) = await ApprovalSequenceResolver.ResolvePinnedSequenceAsync(
            _context,
            step,
            ct);

        var existingPendingSiblings = await _context.ApprovalSteps
            .Include(s => s.Reviewer)
            .Where(s => s.CaseChecklistItemId == step.CaseChecklistItemId
                && s.Id != step.Id
                && (!step.DocumentVersionId.HasValue || s.DocumentVersionId == step.DocumentVersionId)
                && s.Status == ApprovalStepStatus.Pending)
            .OrderBy(s => s.SequenceOrder)
            .ToListAsync(ct);

        var nextConfigured = resolvedStages
            .FirstOrDefault(s => s.SequenceOrder == step.SequenceOrder + 1);

        var itemName = step.CaseChecklistItem?.DocumentName ?? "Checklist document";
        var caseRef = step.OnboardingCase?.ReferenceCode ?? step.OnboardingCaseId.ToString();

        if (nextConfigured is not null &&
            !existingPendingSiblings.Any(s => s.SequenceOrder == nextConfigured.SequenceOrder))
        {
            var nextReviewer = nextConfigured.Reviewer
                ?? await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == nextConfigured.ReviewerId, ct);
            var totalSteps = Math.Max(resolvedStages.Count, Math.Max(step.TotalSteps, nextConfigured.SequenceOrder));
            var nextDueDate = nextConfigured.DueInDays > 0
                ? utcNow.AddDays(nextConfigured.DueInDays)
                : step.CaseChecklistItem?.DueDate;

            var nextStepEntity = new ApprovalStep
            {
                Id = Guid.NewGuid(),
                CaseChecklistItemId = step.CaseChecklistItemId,
                OnboardingCaseId = step.OnboardingCaseId,
                ApprovalWorkflowRunId = step.ApprovalWorkflowRunId,
                DocumentId = step.DocumentId,
                DocumentVersionId = step.DocumentVersionId,
                DocumentVersionNumber = step.DocumentVersionNumber,
                ReviewerId = nextConfigured.ReviewerId,
                SequenceOrder = nextConfigured.SequenceOrder,
                TotalSteps = totalSteps,
                StepName = nextConfigured.StepName,
                Status = ApprovalStepStatus.Pending,
                DueDate = nextDueDate,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };

            _context.ApprovalSteps.Add(nextStepEntity);

            if (step.CaseChecklistItem is not null)
            {
                step.CaseChecklistItem.Status = OnboardingItemStatuses.InReview;
                step.CaseChecklistItem.ReviewerName = nextReviewer?.FullName ?? step.CaseChecklistItem.ReviewerName;
                step.CaseChecklistItem.UpdatedAtUtc = utcNow;
            }

            _context.AuditLogs.Add(new AuditEntry
            {
                Id = Guid.NewGuid(),
                Action = "DocumentApproved",
                ActorId = command.ReviewerUserId.ToString(),
                ActorName = command.ActorName,
                ActorEmail = command.ActorEmail,
                ActorRole = command.ActorRole,
                RelatedCaseId = step.OnboardingCaseId,
                TargetEntity = nameof(ApprovalStep),
                TargetId = step.Id.ToString(),
                Details = BuildStepApprovalDetails(itemName, step, OnboardingItemStatuses.InReview, normalizedComment),
                TimestampUtc = utcNow
            });

            var nextDueText = nextDueDate.HasValue
                ? nextDueDate.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
                : "No due date";
            var nextReviewerDisplay = nextReviewer?.FullName ?? "Assigned reviewer";

            _context.AuditLogs.Add(new AuditEntry
            {
                Id = Guid.NewGuid(),
                Action = "Document routed to reviewer",
                ActorId = command.ReviewerUserId.ToString(),
                ActorName = command.ActorName,
                ActorEmail = command.ActorEmail,
                ActorRole = command.ActorRole,
                RelatedCaseId = step.OnboardingCaseId,
                TargetEntity = nameof(ApprovalStep),
                TargetId = nextStepEntity.Id.ToString(),
                Details = $"Routed '{itemName}' (v{step.DocumentVersionNumber}) for case {caseRef} — {nextConfigured.StepName} (Step {nextStepEntity.SequenceOrder} of {totalSteps}) to reviewer '{nextReviewerDisplay}' (due: {nextDueText}).",
                TimestampUtc = utcNow
            });

            var nextStepDto = new NextApprovalStepDto
            {
                ApprovalStepId = nextStepEntity.Id,
                StepNumber = nextStepEntity.SequenceOrder,
                TotalSteps = totalSteps,
                StepName = nextStepEntity.StepName,
                ReviewerId = nextStepEntity.ReviewerId,
                ReviewerName = nextReviewerDisplay,
                DueDate = nextStepEntity.DueDate
            };

            return new ApprovalOutcomeEffects(
                OnboardingItemStatuses.InReview,
                IsFinalApproval: false,
                CaseCompleted: false,
                CaseCompletionPercentage: CalculateCaseCompletionPercentage(step.OnboardingCase?.Items, step.CaseChecklistItemId, itemApproved: false),
                NextStep: nextStepDto);
        }

        if (existingPendingSiblings.Count > 0)
        {
            var nextPending = existingPendingSiblings[0];
            if (step.CaseChecklistItem is not null)
            {
                step.CaseChecklistItem.Status = OnboardingItemStatuses.InReview;
                step.CaseChecklistItem.UpdatedAtUtc = utcNow;
            }

            _context.AuditLogs.Add(new AuditEntry
            {
                Id = Guid.NewGuid(),
                Action = "DocumentApproved",
                ActorId = command.ReviewerUserId.ToString(),
                ActorName = command.ActorName,
                ActorEmail = command.ActorEmail,
                ActorRole = command.ActorRole,
                RelatedCaseId = step.OnboardingCaseId,
                TargetEntity = nameof(ApprovalStep),
                TargetId = step.Id.ToString(),
                Details = BuildStepApprovalDetails(itemName, step, OnboardingItemStatuses.InReview, normalizedComment),
                TimestampUtc = utcNow
            });

            return new ApprovalOutcomeEffects(
                OnboardingItemStatuses.InReview,
                IsFinalApproval: false,
                CaseCompleted: false,
                CaseCompletionPercentage: CalculateCaseCompletionPercentage(step.OnboardingCase?.Items, step.CaseChecklistItemId, itemApproved: false),
                NextStep: new NextApprovalStepDto
                {
                    ApprovalStepId = nextPending.Id,
                    StepNumber = nextPending.SequenceOrder,
                    TotalSteps = Math.Max(step.TotalSteps, existingPendingSiblings.Max(s => s.SequenceOrder)),
                    StepName = !string.IsNullOrWhiteSpace(nextPending.StepName) ? nextPending.StepName : $"Step {nextPending.SequenceOrder}",
                    ReviewerId = nextPending.ReviewerId,
                    ReviewerName = nextPending.Reviewer?.FullName ?? "Assigned reviewer",
                    DueDate = nextPending.DueDate
                });
        }

        // Final approval — serialize per-case completion checks so concurrent final approvals
        // on different required documents cannot both observe the other as still pending.
        int completionPercentage;
        bool caseCompleted;

        if (_context.Database.IsRelational())
        {
            if (_context.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true)
            {
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $@"SELECT ""Id"" FROM ""OnboardingCases"" WHERE ""Id"" = {step.OnboardingCaseId} FOR UPDATE",
                    ct);
            }

            await _context.OnboardingCaseItems
                .Where(i => i.Id == step.CaseChecklistItemId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(i => i.Status, OnboardingItemStatuses.Approved)
                    .SetProperty(i => i.UpdatedAtUtc, utcNow), ct);

            var freshItems = await _context.OnboardingCaseItems
                .AsNoTracking()
                .Where(i => i.OnboardingCaseId == step.OnboardingCaseId)
                .Select(i => new { i.Id, i.IsRequired, i.Status })
                .ToListAsync(ct);

            var requiredItems = freshItems.Where(i => i.IsRequired).ToList();
            var approvedRequired = requiredItems.Count(i =>
                i.Id == step.CaseChecklistItemId ||
                string.Equals(i.Status, OnboardingItemStatuses.Approved, StringComparison.OrdinalIgnoreCase));
            completionPercentage = requiredItems.Count == 0
                ? 100
                : (int)Math.Round(approvedRequired * 100.0 / requiredItems.Count);
            caseCompleted = requiredItems.Count > 0 && approvedRequired == requiredItems.Count;

            if (caseCompleted)
            {
                await _context.OnboardingCases
                    .Where(c => c.Id == step.OnboardingCaseId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.Status, "Completed")
                        .SetProperty(c => c.UpdatedAtUtc, utcNow), ct);
            }
        }
        else
        {
            if (step.CaseChecklistItem is not null)
            {
                step.CaseChecklistItem.Status = OnboardingItemStatuses.Approved;
                step.CaseChecklistItem.UpdatedAtUtc = utcNow;
            }

            var freshItems = await _context.OnboardingCaseItems
                .AsNoTracking()
                .Where(i => i.OnboardingCaseId == step.OnboardingCaseId)
                .Select(i => new { i.Id, i.IsRequired, i.Status })
                .ToListAsync(ct);

            var requiredItems = freshItems.Where(i => i.IsRequired).ToList();
            var approvedRequired = requiredItems.Count(i =>
                i.Id == step.CaseChecklistItemId ||
                string.Equals(i.Status, OnboardingItemStatuses.Approved, StringComparison.OrdinalIgnoreCase));
            completionPercentage = requiredItems.Count == 0
                ? 100
                : (int)Math.Round(approvedRequired * 100.0 / requiredItems.Count);
            caseCompleted = requiredItems.Count > 0 && approvedRequired == requiredItems.Count;

            if (caseCompleted && step.OnboardingCase is not null)
            {
                step.OnboardingCase.Status = "Completed";
                step.OnboardingCase.UpdatedAtUtc = utcNow;
            }
        }

        var isSequentialFlow = resolvedStages.Count > 1
            || (isFromPinnedRun && resolvedStages.Count > 0 && !string.IsNullOrWhiteSpace(resolvedStages[0].StepName))
            || (!isFromPinnedRun && resolvedStages.Count > 0)
            || step.TotalSteps > 1;
        var finalAuditAction = isSequentialFlow ? "Document approved — final step" : "DocumentApproved";

        _context.AuditLogs.Add(new AuditEntry
        {
            Id = Guid.NewGuid(),
            Action = finalAuditAction,
            ActorId = command.ReviewerUserId.ToString(),
            ActorName = command.ActorName,
            ActorEmail = command.ActorEmail,
            ActorRole = command.ActorRole,
            RelatedCaseId = step.OnboardingCaseId,
            TargetEntity = nameof(ApprovalStep),
            TargetId = step.Id.ToString(),
            Details = BuildStepApprovalDetails(itemName, step, OnboardingItemStatuses.Approved, normalizedComment),
            TimestampUtc = utcNow
        });

        return new ApprovalOutcomeEffects(
            OnboardingItemStatuses.Approved,
            IsFinalApproval: true,
            CaseCompleted: caseCompleted,
            CaseCompletionPercentage: completionPercentage,
            NextStep: null);
    }

    private static string BuildStepApprovalDetails(
        string itemName,
        ApprovalStep step,
        string nextChecklistStatus,
        string? normalizedComment)
    {
        var baseText = $"Approved '{itemName}' (step {step.SequenceOrder}); checklist status is '{nextChecklistStatus}'.";
        return string.IsNullOrWhiteSpace(normalizedComment)
            ? baseText
            : $"{baseText} Comment: {normalizedComment}";
    }

    private static int CalculateCaseCompletionPercentage(
        IEnumerable<OnboardingCaseItem>? caseItems,
        Guid currentItemId,
        bool itemApproved)
    {
        if (caseItems is null)
        {
            return 0;
        }

        var required = caseItems.Where(i => i.IsRequired).ToList();
        if (required.Count == 0)
        {
            return 0;
        }

        var approvedCount = required.Count(i =>
            (i.Id == currentItemId && itemApproved) ||
            (i.Id != currentItemId && string.Equals(i.Status, OnboardingItemStatuses.Approved, StringComparison.OrdinalIgnoreCase)));

        return (int)Math.Round(approvedCount * 100.0 / required.Count);
    }

    private static ApproveStepResult ApprovedResult(
        ApprovalStep step,
        ApprovalOutcomeEffects effects,
        Guid approvedByUserId,
        DateTime approvedAtUtc,
        string? comment)
    {
        var message = effects.IsFinalApproval
            ? "Document approved successfully!"
            : $"Step approved. Routed to {effects.NextStep?.StepName ?? "next reviewer"}.";

        return new ApproveStepResult
        {
            Outcome = ApproveStepOutcome.Approved,
            Message = message,
            Response = new ApproveStepResponseDto
            {
                ApprovalStepId = step.Id,
                ChecklistItemId = step.CaseChecklistItemId,
                OnboardingCaseId = step.OnboardingCaseId,
                StepStatus = nameof(ApprovalStepStatus.Approved),
                ChecklistItemStatus = effects.ChecklistItemStatus,
                ItemStatus = effects.ChecklistItemStatus,
                IsFinalApproval = effects.IsFinalApproval,
                CaseCompleted = effects.CaseCompleted,
                CaseCompletionPercentage = effects.CaseCompletionPercentage,
                NextStep = effects.NextStep,
                ApprovedByUserId = approvedByUserId,
                ApprovedAtUtc = approvedAtUtc,
                Comment = comment,
                Message = message
            }
        };
    }
}
