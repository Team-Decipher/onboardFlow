using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Checklists.DTOs;

namespace OnboardFlow.Api.Modules.Checklists.Services;

public enum ApprovalWorkflowUpdateOutcome
{
    Succeeded = 0,
    NotFound = 1,
    ValidationFailed = 2
}

public sealed class ApprovalWorkflowUpdateResult
{
    public ApprovalWorkflowUpdateOutcome Outcome { get; init; }
    public ChecklistItemApprovalWorkflowDto? Workflow { get; init; }
    public string? Message { get; init; }
    public IReadOnlyDictionary<string, string[]> Errors { get; init; } = new Dictionary<string, string[]>();
}

public interface IChecklistApprovalWorkflowService
{
    Task<ChecklistItemApprovalWorkflowDto?> GetWorkflowAsync(
        Guid checklistId,
        Guid itemId,
        CancellationToken ct = default);

    Task<ApprovalWorkflowUpdateResult> UpdateWorkflowAsync(
        Guid checklistId,
        Guid itemId,
        UpdateChecklistItemApprovalStepsRequestDto request,
        ClaimsPrincipal actor,
        CancellationToken ct = default);
}
