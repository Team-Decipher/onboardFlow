using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

internal sealed record ResolvedWorkflowStage(
    int SequenceOrder,
    string StepName,
    Guid ReviewerId,
    User? Reviewer,
    int DueInDays);

internal static class ApprovalSequenceResolver
{
    public static async Task<IReadOnlyList<ChecklistItemApprovalStep>> ResolveConfiguredSequenceAsync(
        AppDbContext context,
        OnboardingCaseItem? item,
        OnboardingCase? onboardingCase,
        CancellationToken ct)
    {
        if (item is null)
        {
            return Array.Empty<ChecklistItemApprovalStep>();
        }

        if (item.ChecklistItemId.HasValue)
        {
            var directSteps = await context.ChecklistItemApprovalSteps
                .AsNoTracking()
                .Include(s => s.Reviewer)
                .Where(s => s.ChecklistItemId == item.ChecklistItemId.Value)
                .OrderBy(s => s.SequenceOrder)
                .ToListAsync(ct);

            if (directSteps.Count > 0)
            {
                return directSteps;
            }
        }

        // Legacy/fallback lookup via the case's ClientType -> DefaultChecklistTemplate -> ChecklistItem by DocumentName
        var clientTypeId = onboardingCase?.ClientTypeId
            ?? await context.OnboardingCases
                .AsNoTracking()
                .Where(c => c.Id == item.OnboardingCaseId)
                .Select(c => (Guid?)c.ClientTypeId)
                .FirstOrDefaultAsync(ct);

        if (!clientTypeId.HasValue)
        {
            return Array.Empty<ChecklistItemApprovalStep>();
        }

        var defaultTemplateId = await context.ClientTypes
            .AsNoTracking()
            .Where(t => t.Id == clientTypeId.Value)
            .Select(t => t.DefaultChecklistTemplateId)
            .FirstOrDefaultAsync(ct);

        if (!defaultTemplateId.HasValue)
        {
            return Array.Empty<ChecklistItemApprovalStep>();
        }

        var normalizedDocName = item.DocumentName.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalizedDocName))
        {
            return Array.Empty<ChecklistItemApprovalStep>();
        }

        var templateItemId = await context.ChecklistItems
            .AsNoTracking()
            .Where(ci => ci.ChecklistTemplateId == defaultTemplateId.Value
                && ci.DocumentName.ToLower() == normalizedDocName)
            .Select(ci => (Guid?)ci.Id)
            .FirstOrDefaultAsync(ct);

        if (!templateItemId.HasValue)
        {
            return Array.Empty<ChecklistItemApprovalStep>();
        }

        return await context.ChecklistItemApprovalSteps
            .AsNoTracking()
            .Include(s => s.Reviewer)
            .Where(s => s.ChecklistItemId == templateItemId.Value)
            .OrderBy(s => s.SequenceOrder)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Resolves the ordered workflow stages for an active runtime approval step.
    /// Always prefers the pinned <see cref="ApprovalWorkflowRun"/> snapshot captured when review started,
    /// falling back to the live template sequence only for legacy steps without a workflow run.
    /// </summary>
    public static async Task<(IReadOnlyList<ResolvedWorkflowStage> Stages, bool IsFromPinnedRun)> ResolvePinnedOrConfiguredSequenceAsync(
        AppDbContext context,
        ApprovalStep runtimeStep,
        CancellationToken ct)
    {
        Guid? runId = runtimeStep.ApprovalWorkflowRunId;
        if (!runId.HasValue)
        {
            runId = runtimeStep.DocumentVersionId.HasValue
                ? await context.ApprovalWorkflowRuns
                    .AsNoTracking()
                    .Where(r => r.CaseChecklistItemId == runtimeStep.CaseChecklistItemId
                        && r.DocumentVersionId == runtimeStep.DocumentVersionId.Value)
                    .Select(r => (Guid?)r.Id)
                    .FirstOrDefaultAsync(ct)
                : await context.ApprovalWorkflowRuns
                    .AsNoTracking()
                    .Where(r => r.CaseChecklistItemId == runtimeStep.CaseChecklistItemId
                        && r.DocumentVersionId == null
                        && r.DocumentVersionNumber == runtimeStep.DocumentVersionNumber)
                    .Select(r => (Guid?)r.Id)
                    .FirstOrDefaultAsync(ct);
        }

        if (runId.HasValue)
        {
            var pinnedSteps = await context.ApprovalWorkflowRunSteps
                .AsNoTracking()
                .Include(rs => rs.Reviewer)
                .Where(rs => rs.ApprovalWorkflowRunId == runId.Value)
                .OrderBy(rs => rs.SequenceOrder)
                .ToListAsync(ct);

            if (pinnedSteps.Count > 0)
            {
                return (
                    pinnedSteps.Select(rs => new ResolvedWorkflowStage(
                        rs.SequenceOrder,
                        rs.StepName,
                        rs.ReviewerId,
                        rs.Reviewer,
                        rs.DueInDays)).ToList(),
                    true);
            }
        }

        var configured = await ResolveConfiguredSequenceAsync(
            context,
            runtimeStep.CaseChecklistItem,
            runtimeStep.OnboardingCase,
            ct);

        return (
            configured.Select(cs => new ResolvedWorkflowStage(
                cs.SequenceOrder,
                cs.StepName,
                cs.ReviewerId,
                cs.Reviewer,
                cs.DueInDays)).ToList(),
            false);
    }
}
