using System;
using System.Collections.Generic;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Onboarding.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Shared helper for checking whether an approval step is still pending and mutable.
/// Reused by US-33 (Reassign Reviewer) and US-34 (Set Approval Due Date).
/// </summary>
internal static class ApprovalStepStateHelper
{
    private static readonly HashSet<string> PendingMutableStatuses = new(StringComparer.OrdinalIgnoreCase)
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

    public static bool IsPendingMutableStep(ApprovalStep step)
    {
        if (!PendingMutableStatuses.Contains(step.Status.ToString()))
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
}
