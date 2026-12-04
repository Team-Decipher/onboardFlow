using System;
using System.ComponentModel.DataAnnotations;

namespace OnboardFlow.Api.Modules.Approvals.DTOs;

public sealed class ReassignReviewerRequestDto
{
    [Required]
    public Guid NewReviewerId { get; set; }
}

public sealed record ReassignReviewerCommand(
    Guid ApprovalStepId,
    Guid NewReviewerId,
    Guid? ActorUserId,
    string? ActorName,
    string? ActorEmail,
    string? ActorRole);

public sealed class ReassignReviewerResponseDto
{
    public Guid ApprovalStepId { get; set; }
    public Guid OnboardingCaseId { get; set; }
    public Guid CaseChecklistItemId { get; set; }
    public Guid PreviousReviewerId { get; set; }
    public string PreviousReviewerName { get; set; } = string.Empty;
    public Guid NewReviewerId { get; set; }
    public string NewReviewerName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime ReassignedAtUtc { get; set; }
}

public enum ReassignReviewerOutcome
{
    Succeeded,
    NotFound,
    ValidationFailed,
    Conflict
}

public sealed class ReassignReviewerResult
{
    public ReassignReviewerOutcome Outcome { get; init; }
    public string Message { get; init; } = string.Empty;
    public ReassignReviewerResponseDto? Response { get; init; }
}

public sealed class ActiveReviewerOptionDto
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
}
