using System;
using OnboardFlow.Api.Modules.Approvals.Domain;

namespace OnboardFlow.Api.Modules.Approvals.DTOs;

public sealed class ApprovalStepDto
{
    public Guid Id { get; set; }
    public Guid CaseChecklistItemId { get; set; }
    public Guid OnboardingCaseId { get; set; }
    public Guid? DocumentId { get; set; }
    public Guid? DocumentVersionId { get; set; }
    public int DocumentVersionNumber { get; set; } = 1;
    public Guid ReviewerId { get; set; }
    public string ReviewerName { get; set; } = string.Empty;
    public int SequenceOrder { get; set; } = 1;
    public int TotalSteps { get; set; } = 1;
    public string StepName { get; set; } = string.Empty;
    public string Status { get; set; } = nameof(ApprovalStepStatus.Pending);
    public string? DecisionComment { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

public sealed record RouteDocumentCommand(
    Guid CaseId,
    Guid ChecklistItemId,
    Guid? DocumentId = null,
    Guid? DocumentVersionId = null,
    int? DocumentVersionNumber = null,
    string? UploadedFileName = null,
    Guid? ActorId = null,
    string? ActorName = null,
    string? ActorEmail = null,
    string? ActorRole = null);

public sealed class RouteDocumentResult
{
    public bool Found { get; init; } = true;
    public bool HasDocument { get; init; } = true;
    public bool Routed { get; init; }
    public bool AlreadyRouted { get; init; }
    public string Status { get; init; } = string.Empty;
    public ApprovalStepDto? ApprovalStep { get; init; }
    public string? Warning { get; init; }
}

public sealed class RouteDocumentResponseDto
{
    public bool Routed { get; set; }
    public string Status { get; set; } = string.Empty;
    public ApprovalStepDto? ApprovalStep { get; set; }
    public string? Warning { get; set; }
    public bool AlreadyRouted { get; set; }
}
