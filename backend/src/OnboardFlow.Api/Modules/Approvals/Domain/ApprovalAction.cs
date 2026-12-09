using System;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Domain;

/// <summary>
/// Records an individual reviewer decision action taken on a runtime approval step.
/// </summary>
public class ApprovalAction
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ApprovalStepId { get; set; }
    public ApprovalStep? ApprovalStep { get; set; }

    public Guid? DocumentVersionId { get; set; }

    public Guid DecidedByUserId { get; set; }
    public User? DecidedByUser { get; set; }

    public ApprovalActionDecision Decision { get; set; }
    public string? Comment { get; set; }
    public DateTime DecidedAtUtc { get; set; } = DateTime.UtcNow;
}
