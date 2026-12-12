using System;
using System.Collections.Generic;

namespace OnboardFlow.Api.Modules.Cases.DTOs;

public class CaseDetailDto
{
    public Guid Id { get; set; }
    public Guid ClientOrganisationId { get; set; }
    public string CaseReference { get; set; } = string.Empty;
    public string ClientCode { get; set; } = string.Empty;
    public string ClientOrganisationName { get; set; } = string.Empty;
    public string ClientTypeName { get; set; } = string.Empty;
    public string ChecklistTemplateName { get; set; } = string.Empty;
    public string CaseOwnerName { get; set; } = string.Empty;
    public string? CaseOwnerEmail { get; set; }
    public DateTime StartDate { get; set; }
    public string Stage { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int ProgressPercentage { get; set; }
    public int RequiredApprovedCount { get; set; }
    public int RequiredTotalCount { get; set; }

    public string? AttentionBannerMessage { get; set; }
    public string? AttentionBannerSubtitle { get; set; }

    public List<CaseDetailChecklistItemDto> ChecklistItems { get; set; } = new();
    public List<CaseDetailApprovalStepDto> ApprovalSteps { get; set; } = new();
    public List<CaseDetailTimelineEventDto> TimelineEvents { get; set; } = new();
}

public class CaseDetailChecklistItemDto
{
    public Guid Id { get; set; }
    public string DocumentName { get; set; } = string.Empty;
    public string RequirementType { get; set; } = "Required"; // "Required" or "Optional"
    public bool IsRequired { get; set; } = true;
    public string AssignedReviewer { get; set; } = string.Empty;
    public Guid? AssignedReviewerId { get; set; }
    public DateTime? DueDate { get; set; }
    public string DueDateDisplay { get; set; } = string.Empty;
    public string Status { get; set; } = "Not submitted"; // "Approved", "Pending review", "Needs correction", "Rejected", "Not submitted"
    public string? RejectionComment { get; set; }
    public int? CurrentVersionNumber { get; set; }
}

public class CaseDetailApprovalStepDto
{
    public Guid Id { get; set; }
    public Guid? CaseChecklistItemId { get; set; }
    public string? DocumentName { get; set; }
    public string Step { get; set; } = string.Empty; // "Legal Review", "Finance Review", "Final Approval"
    public string Reviewer { get; set; } = string.Empty; // "Rowan Ellis", "Taylor Brooks", "Morgan Bell"
    public Guid? ReviewerId { get; set; }
    public DateTime? DueDate { get; set; }
    public string DueDateDisplay { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending review"; // "Pending review", "Awaiting prior step", "Approved"
}

public class CaseDetailTimelineEventDto
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string DateDisplay { get; set; } = string.Empty; // e.g. "19 Oct · 09:10 · 2026"
    public string Title { get; set; } = string.Empty; // e.g. "Ownership declaration assigned"
    public string Description { get; set; } = string.Empty; // e.g. "Rowan Ellis · Legal Review"
    public string Status { get; set; } = "Completed";
    public DateTime TimestampUtc { get; set; }
}
