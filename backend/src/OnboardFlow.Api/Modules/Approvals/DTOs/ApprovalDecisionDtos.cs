using System;
using System.ComponentModel.DataAnnotations;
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

/// <summary>Reason required when returning a document for correction.</summary>
public sealed class ReturnForCorrectionRequestDto
{
    [StringLength(2000)]
    public string? Reason { get; set; }
    public Guid? ApprovalStepId { get; set; }
}

/// <summary>Result of returning a document review step to the client.</summary>
public sealed class ReturnForCorrectionResponseDto
{
    public Guid ApprovalStepId { get; set; }
    public Guid? DocumentId { get; set; }
    public Guid CaseId { get; set; }
    public Guid ChecklistItemId { get; set; }
    public string StepStatus { get; set; } = "Rejected";
    public string ChecklistItemStatus { get; set; } = OnboardingItemStatuses.NeedsCorrection;
    public string Reason { get; set; } = string.Empty;
    public Guid ReturnedById { get; set; }
    public string ReturnedByName { get; set; } = string.Empty;
    public DateTime ReturnedAtUtc { get; set; }
}

public sealed class ReturnForCorrectionResult
{
    public ApprovalDecisionOutcome Outcome { get; init; }
    public string? Message { get; init; }
    public string[] Errors { get; init; } = Array.Empty<string>();
    public ReturnForCorrectionResponseDto? Data { get; init; }
}

public sealed class ApproveStepRequestDto
{
    [StringLength(2000)]
    public string? Comment { get; set; }
}

public sealed class ApproveStepResponseDto
{
    public Guid ApprovalStepId { get; set; }
    public Guid ChecklistItemId { get; set; }
    public Guid OnboardingCaseId { get; set; }
    public string StepStatus { get; set; } = string.Empty;
    public string ChecklistItemStatus { get; set; } = string.Empty;
    public Guid ApprovedByUserId { get; set; }
    public DateTime ApprovedAtUtc { get; set; }
    public string? Comment { get; set; }
    public string Message { get; set; } = string.Empty;
}

public enum ApproveStepOutcome
{
    Approved = 0,
    NotFound = 1,
    Forbidden = 2,
    Conflict = 3
}

public sealed record ApproveStepCommand(
    Guid ApprovalStepId,
    Guid ReviewerUserId,
    string? Comment = null,
    string? ActorName = null,
    string? ActorEmail = null,
    string? ActorRole = null);

public sealed class ApproveStepResult
{
    public ApproveStepOutcome Outcome { get; init; }
    public string Message { get; init; } = string.Empty;
    public ApproveStepResponseDto? Response { get; init; }
}
