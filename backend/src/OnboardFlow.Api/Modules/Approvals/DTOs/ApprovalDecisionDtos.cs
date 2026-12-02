using System;
using OnboardFlow.Api.Modules.Onboarding.Domain;

namespace OnboardFlow.Api.Modules.Approvals.DTOs;

public sealed class RejectDocumentRequestDto
{
    public string? RejectionComment { get; set; }
    public Guid? ApprovalStepId { get; set; }
}

public sealed class RejectDocumentResponseDto
{
    public Guid ApprovalStepId { get; set; }
    public Guid? DocumentId { get; set; }
    public Guid CaseId { get; set; }
    public Guid ChecklistItemId { get; set; }
    public string StepStatus { get; set; } = "Rejected";
    public string ChecklistItemStatus { get; set; } = OnboardingItemStatuses.Rejected;
    public string RejectionComment { get; set; } = string.Empty;
    public Guid RejectedById { get; set; }
    public string RejectedByName { get; set; } = string.Empty;
    public DateTime RejectedAtUtc { get; set; }
}

public enum ApprovalDecisionOutcome
{
    Succeeded = 0,
    ValidationFailed = 1,
    NotFound = 2,
    Forbidden = 3,
    Conflict = 4
}

public sealed class RejectDocumentResult
{
    public ApprovalDecisionOutcome Outcome { get; init; }
    public string? Message { get; init; }
    public string[] Errors { get; init; } = Array.Empty<string>();
    public RejectDocumentResponseDto? Data { get; init; }
}
