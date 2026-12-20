using System;
using System.ComponentModel.DataAnnotations;

namespace OnboardFlow.Api.Modules.Approvals.DTOs;

public sealed class SetApprovalStepDueDateRequestDto
{
    [Required]
    public DateTime DueDate { get; set; }
}

public sealed record SetApprovalStepDueDateCommand(
    Guid ApprovalStepId,
    DateTime DueDate,
    Guid? ActorUserId,
    string? ActorName,
    string? ActorEmail,
    string? ActorRole);

public sealed class SetApprovalStepDueDateResponseDto
{
    public Guid ApprovalStepId { get; set; }
    public Guid OnboardingCaseId { get; set; }
    public Guid CaseChecklistItemId { get; set; }
    public DateTime? PreviousDueDate { get; set; }
    public DateTime DueDate { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public enum SetApprovalStepDueDateOutcome
{
    Succeeded,
    NotFound,
    ValidationFailed,
    Conflict
}

public sealed class SetApprovalStepDueDateResult
{
    public SetApprovalStepDueDateOutcome Outcome { get; init; }
    public string Message { get; init; } = string.Empty;
    public SetApprovalStepDueDateResponseDto? Response { get; init; }
}
