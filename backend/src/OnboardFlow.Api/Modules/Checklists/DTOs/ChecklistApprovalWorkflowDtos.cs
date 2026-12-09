using System;
using System.Collections.Generic;

namespace OnboardFlow.Api.Modules.Checklists.DTOs;

public sealed class ChecklistItemApprovalStepDto
{
    public Guid Id { get; set; }
    public int SequenceOrder { get; set; }
    public string StepName { get; set; } = string.Empty;
    public Guid ReviewerId { get; set; }
    public string ReviewerName { get; set; } = string.Empty;
    public int DueInDays { get; set; }
}

public sealed class EligibleReviewerDto
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}

public sealed class ChecklistItemApprovalWorkflowDto
{
    public Guid ItemId { get; set; }
    public string DocumentName { get; set; } = string.Empty;
    public Guid ChecklistId { get; set; }
    public string ChecklistName { get; set; } = string.Empty;
    public List<ChecklistItemApprovalStepDto> Steps { get; set; } = new();
    public List<EligibleReviewerDto> EligibleReviewers { get; set; } = new();
}

public sealed class ChecklistItemApprovalStepInputDto
{
    public int SequenceOrder { get; set; }
    public string StepName { get; set; } = string.Empty;
    public Guid ReviewerId { get; set; }
    public int DueInDays { get; set; }
}

public sealed class UpdateChecklistItemApprovalStepsRequestDto
{
    public List<ChecklistItemApprovalStepInputDto> Steps { get; set; } = new();
}
