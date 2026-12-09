using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Onboarding.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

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
}
