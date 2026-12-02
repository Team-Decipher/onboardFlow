using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Services;

namespace OnboardFlow.Api.Controllers;

[ApiController]
[Authorize]
public sealed class ApprovalStepsController : ControllerBase
{
    private readonly IApprovalService _approvalService;

    public ApprovalStepsController(IApprovalService approvalService)
    {
        _approvalService = approvalService;
    }

    /// <summary>
    /// POST /api/approval-steps/{stepId}/approve
    /// US-28: Approves a pending approval step assigned to the authenticated reviewer.
    /// </summary>
    [HttpPost("api/approval-steps/{stepId:guid}/approve")]
    [Authorize(Roles = AppRoles.Reviewer)]
    [ProducesResponseType(typeof(ApproveStepResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApproveStepResponseDto>> ApproveStep(
        Guid stepId,
        [FromBody] ApproveStepRequestDto? request = null,
        CancellationToken ct = default)
    {
        if (!TryGetAuthenticatedUserId(out var reviewerId))
        {
            return Unauthorized(new { message = "Authenticated reviewer identity could not be resolved." });
        }

        var actorName = User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");
        var actorEmail = User?.FindFirstValue(ClaimTypes.Email) ?? User?.FindFirstValue("email");
        var actorRole = User?.FindFirstValue(ClaimTypes.Role) ?? User?.FindFirstValue("role");

        var command = new ApproveStepCommand(
            ApprovalStepId: stepId,
            ReviewerUserId: reviewerId,
            Comment: request?.Comment,
            ActorName: actorName,
            ActorEmail: actorEmail,
            ActorRole: actorRole);

        var result = await _approvalService.ApproveStepAsync(command, ct);

        return result.Outcome switch
        {
            ApproveStepOutcome.Approved => Ok(result.Response),
            ApproveStepOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { message = result.Message }),
            ApproveStepOutcome.Conflict => Conflict(new { message = result.Message }),
            _ => NotFound(new { message = result.Message })
        };
    }

    private bool TryGetAuthenticatedUserId(out Guid userId)
    {
        var raw = User?.FindFirstValue("userId")
            ?? User?.FindFirstValue("sub")
            ?? User?.FindFirstValue(ClaimTypes.NameIdentifier);

        return Guid.TryParse(raw, out userId);
    }
}
