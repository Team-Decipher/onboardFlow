using System;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Domain;

/// <summary>
/// Immutable snapshot of a single stage in an <see cref="ApprovalWorkflowRun"/> captured when review starts.
/// </summary>
public class ApprovalWorkflowRunStep
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ApprovalWorkflowRunId { get; set; }
    public ApprovalWorkflowRun? ApprovalWorkflowRun { get; set; }

    public int SequenceOrder { get; set; } = 1;
    public string StepName { get; set; } = string.Empty;

    public Guid ReviewerId { get; set; }
    public User? Reviewer { get; set; }

    public int DueInDays { get; set; } = 2;
}
