using System;
using System.Collections.Generic;
using OnboardFlow.Api.Modules.Onboarding.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Domain;

/// <summary>
/// Represents a pinned sequential approval workflow run created when a specific document version enters review.
/// Guarantees that subsequent edits to the checklist template do not mutate in-flight review runs and
/// enforces one workflow run per routed document version.
/// </summary>
public class ApprovalWorkflowRun
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CaseChecklistItemId { get; set; }
    public OnboardingCaseItem? CaseChecklistItem { get; set; }

    public Guid OnboardingCaseId { get; set; }
    public OnboardingCase? OnboardingCase { get; set; }

    public Guid? DocumentId { get; set; }
    public Guid? DocumentVersionId { get; set; }
    public int DocumentVersionNumber { get; set; } = 1;

    public int TotalSteps { get; set; } = 1;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<ApprovalWorkflowRunStep> SnapshotSteps { get; set; } = new List<ApprovalWorkflowRunStep>();
    public ICollection<ApprovalStep> Steps { get; set; } = new List<ApprovalStep>();
}
