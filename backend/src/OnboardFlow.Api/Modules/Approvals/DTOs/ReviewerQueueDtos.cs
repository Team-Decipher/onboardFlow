using System;
using System.Collections.Generic;

namespace OnboardFlow.Api.Modules.Approvals.DTOs;

public sealed class ReviewerQueueSummaryDto
{
    public int PendingCount { get; set; }
    public int DueTodayCount { get; set; }
    public int OverdueCount { get; set; }
    public int OldestOverdueDays { get; set; }
    public int CompletedThisWeekCount { get; set; }
}

public sealed class ReviewerQueueItemDto
{
    public Guid ApprovalStepId { get; set; }
    public Guid CaseId { get; set; }
    public string CaseCode { get; set; } = string.Empty;
    public string ClientOrganisationName { get; set; } = string.Empty;
    public Guid ChecklistItemId { get; set; }
    public string ChecklistItemName { get; set; } = string.Empty;
    public Guid? DocumentId { get; set; }
    public Guid? DocumentVersionId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public int VersionNumber { get; set; } = 1;
    public string StageName { get; set; } = string.Empty;
    public string StepName { get; set; } = string.Empty;
    public int SequenceOrder { get; set; } = 1;
    public int TotalSteps { get; set; } = 1;
    public DateTime UploadedAt { get; set; }
    public string UploadedByName { get; set; } = string.Empty;
    public DateTime? DueDate { get; set; }
    public bool IsOverdue { get; set; }
    public string Status { get; set; } = "In review";
}

public sealed class ReviewerQueueResponseDto
{
    public ReviewerQueueSummaryDto Summary { get; set; } = new();
    public IReadOnlyList<ReviewerQueueItemDto> Items { get; set; } = Array.Empty<ReviewerQueueItemDto>();
}

public sealed record ReviewerQueueQuery(
    string? Search = null,
    string? DueDate = null,
    bool OverdueOnly = false);

public sealed class ReviewTaskDetailDto
{
    public Guid ApprovalStepId { get; set; }
    public Guid CaseId { get; set; }
    public string CaseCode { get; set; } = string.Empty;
    public string ClientOrganisationName { get; set; } = string.Empty;
    public Guid ChecklistItemId { get; set; }
    public string ChecklistItemName { get; set; } = string.Empty;
    public Guid? DocumentId { get; set; }
    public Guid? DocumentVersionId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public int VersionNumber { get; set; } = 1;
    public DateTime UploadedAt { get; set; }
    public string UploadedByName { get; set; } = string.Empty;
    public string StageName { get; set; } = string.Empty;
    public string StepName { get; set; } = string.Empty;
    public string? NextStepName { get; set; }
    public int StepNumber { get; set; } = 1;
    public int TotalSteps { get; set; } = 1;
    public string AssignedReviewerName { get; set; } = string.Empty;
    public DateTime? DueDate { get; set; }
    public bool IsOverdue { get; set; }
    public string Status { get; set; } = "In review";
    public string ChecklistItemStatus { get; set; } = "In review";
    public string ChecklistInstructions { get; set; } = string.Empty;
}

public enum ReviewTaskAccessOutcome
{
    Found = 0,
    NotFound = 1,
    Forbidden = 2,
    Conflict = 3
}

public sealed class ReviewTaskDetailResult
{
    public ReviewTaskAccessOutcome Outcome { get; init; }
    public string? Message { get; init; }
    public ReviewTaskDetailDto? Task { get; init; }
}
