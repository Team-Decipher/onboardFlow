using System;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Checklists.Domain;

/// <summary>
/// Represents an administrator-defined sequential approval step on a checklist template item.
/// </summary>
public class ChecklistItemApprovalStep
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ChecklistItemId { get; set; }
    public ChecklistItem? ChecklistItem { get; set; }

    public int SequenceOrder { get; set; } = 1;
    public string StepName { get; set; } = string.Empty;

    public Guid ReviewerId { get; set; }
    public User? Reviewer { get; set; }

    public int DueInDays { get; set; } = 2;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; set; }
}
