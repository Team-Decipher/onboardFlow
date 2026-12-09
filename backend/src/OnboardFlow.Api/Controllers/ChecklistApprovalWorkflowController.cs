using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Modules.Checklists.DTOs;
using OnboardFlow.Api.Modules.Checklists.Services;

namespace OnboardFlow.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthorizationPolicies.RequireAdmin)]
public sealed class ChecklistApprovalWorkflowController : ControllerBase
{
    private readonly IChecklistApprovalWorkflowService _workflowService;

    public ChecklistApprovalWorkflowController(IChecklistApprovalWorkflowService workflowService)
    {
        _workflowService = workflowService;
    }

    [HttpGet("api/checklists/{checklistId:guid}/items/{itemId:guid}/approval-steps")]
    [HttpGet("api/checklist-templates/{checklistId:guid}/items/{itemId:guid}/approval-steps")]
    [ProducesResponseType(typeof(ChecklistItemApprovalWorkflowDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ChecklistItemApprovalWorkflowDto>> GetApprovalSteps(
        Guid checklistId,
        Guid itemId,
        CancellationToken ct = default)
    {
        var workflow = await _workflowService.GetWorkflowAsync(checklistId, itemId, ct);
        if (workflow is null)
        {
            return NotFound(new ProblemDetails
            {
                Title = "Checklist Item Not Found",
                Detail = $"Checklist item '{itemId}' was not found on checklist '{checklistId}'.",
                Status = StatusCodes.Status404NotFound
            });
        }

        return Ok(workflow);
    }

    [HttpPut("api/checklists/{checklistId:guid}/items/{itemId:guid}/approval-steps")]
    [HttpPut("api/checklist-templates/{checklistId:guid}/items/{itemId:guid}/approval-steps")]
    [ProducesResponseType(typeof(ChecklistItemApprovalWorkflowDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ChecklistItemApprovalWorkflowDto>> UpdateApprovalSteps(
        Guid checklistId,
        Guid itemId,
        [FromBody] UpdateChecklistItemApprovalStepsRequestDto? request,
        CancellationToken ct = default)
    {
        var result = await _workflowService.UpdateWorkflowAsync(
            checklistId,
            itemId,
            request ?? new UpdateChecklistItemApprovalStepsRequestDto(),
            User,
            ct);

        return result.Outcome switch
        {
            ApprovalWorkflowUpdateOutcome.Succeeded => Ok(result.Workflow),
            ApprovalWorkflowUpdateOutcome.NotFound => NotFound(new ProblemDetails
            {
                Title = "Checklist Item Not Found",
                Detail = result.Message,
                Status = StatusCodes.Status404NotFound
            }),
            _ => BadRequest(new
            {
                title = "Invalid Approval Workflow",
                status = StatusCodes.Status400BadRequest,
                message = result.Message,
                errors = result.Errors
            })
        };
    }
}
