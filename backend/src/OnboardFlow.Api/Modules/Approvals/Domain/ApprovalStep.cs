using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Domain;

/// <summary>
/// Represents an approval/review step for an uploaded document on a case checklist item.
/// Structured with SequenceOrder to support upcoming sequential/multi-stage approvals (US-27 to US-34).
/// </summary>
public class ApprovalStep
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CaseChecklistItemId { get; set; }
    public OnboardingCaseItem? CaseChecklistItem { get; set; }

    public Guid OnboardingCaseId { get; set; }
    public OnboardingCase? OnboardingCase { get; set; }

    public Guid? ApprovalWorkflowRunId { get; set; }
    public ApprovalWorkflowRun? ApprovalWorkflowRun { get; set; }

    public Guid? DocumentId { get; set; }
    public Guid? DocumentVersionId { get; set; }
    public int DocumentVersionNumber { get; set; } = 1;

    public Guid ReviewerId { get; set; }
    public User? Reviewer { get; set; }

    public int SequenceOrder { get; set; } = 1;
    public int TotalSteps { get; set; } = 1;
    public string StepName { get; set; } = string.Empty;
    public ApprovalStepStatus Status { get; set; } = ApprovalStepStatus.Pending;

    public DateTime? DueDate { get; set; }

    public string? DecisionComment { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }

    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; set; }

    public ICollection<ApprovalAction> Actions { get; set; } = new List<ApprovalAction>();

    [NotMapped]
    public DateTime CreatedAt
    {
        get => CreatedAtUtc;
        set => CreatedAtUtc = value;
    }

    [NotMapped]
    public DateTime? DecidedAt
    {
        get => ReviewedAtUtc;
        set => ReviewedAtUtc = value;
    }
}
