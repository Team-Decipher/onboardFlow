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
    private readonly IApprovalReassignmentService? _reassignmentService;
    private readonly IApprovalDueDateService? _dueDateService;

    public ApprovalStepsController(
        IApprovalService approvalService,
        IApprovalReassignmentService? reassignmentService = null,
        IApprovalDueDateService? dueDateService = null)
    {
        _approvalService = approvalService;
        _reassignmentService = reassignmentService;
        _dueDateService = dueDateService;
    }

    /// <summary>
    /// POST /api/approval-steps/{stepId}/approve
    /// POST /api/approvals/{stepId}/approve
    /// US-28 &amp; US-32: Approves a pending approval step assigned to the authenticated reviewer and advances sequential routing if configured.
    /// </summary>
    [HttpPost("api/approval-steps/{stepId:guid}/approve")]
    [HttpPost("api/approvals/{stepId:guid}/approve")]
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

    /// <summary>
    /// GET /api/approval-steps/reviewers
    /// US-33: Returns active users with the Reviewer role eligible for task reassignment.
    /// </summary>
    [HttpGet("api/approval-steps/reviewers")]
    [Authorize(Roles = $"{AppRoles.Administrator},{AppRoles.OnboardingManager}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetActiveReviewers(CancellationToken ct = default)
    {
        if (_reassignmentService is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Reassignment service is not configured." });
        }

        var reviewers = await _reassignmentService.GetActiveReviewersAsync(ct);
        return Ok(reviewers);
    }

    /// <summary>
    /// POST /api/approval-steps/{stepId}/reassign
    /// US-33: Reassigns a Pending approval step to another active Reviewer and writes an audit entry.
    /// </summary>
    [HttpPost("api/approval-steps/{stepId:guid}/reassign")]
    [Authorize(Roles = $"{AppRoles.Administrator},{AppRoles.OnboardingManager}")]
    [ProducesResponseType(typeof(ReassignReviewerResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReassignReviewerResponseDto>> ReassignReviewer(
        Guid stepId,
        [FromBody] ReassignReviewerRequestDto? request,
        CancellationToken ct = default)
    {
        if (_reassignmentService is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Reassignment service is not configured." });
        }

        if (!TryGetAuthenticatedUserId(out var actorUserId))
        {
            return Unauthorized(new { message = "Authenticated user identity could not be resolved." });
        }

        if (request is null || request.NewReviewerId == Guid.Empty)
        {
            return BadRequest(new { message = "A replacement reviewer must be selected." });
        }

        var actorName = User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");
        var actorEmail = User?.FindFirstValue(ClaimTypes.Email) ?? User?.FindFirstValue("email");
        var actorRole = User?.FindFirstValue(ClaimTypes.Role) ?? User?.FindFirstValue("role");

        var command = new ReassignReviewerCommand(
            ApprovalStepId: stepId,
            NewReviewerId: request.NewReviewerId,
            ActorUserId: actorUserId,
            ActorName: actorName,
            ActorEmail: actorEmail,
            ActorRole: actorRole);

        var result = await _reassignmentService.ReassignReviewerAsync(command, ct);

        return result.Outcome switch
        {
            ReassignReviewerOutcome.Succeeded => Ok(result.Response),
            ReassignReviewerOutcome.ValidationFailed => BadRequest(new { message = result.Message }),
            ReassignReviewerOutcome.Conflict => Conflict(new { message = result.Message }),
            _ => NotFound(new { message = result.Message })
        };
    }

    /// <summary>
    /// PUT /api/approval-steps/{stepId}/due-date
    /// US-34: Sets or updates the due date for a Pending approval step and writes an audit entry.
    /// </summary>
    [HttpPut("api/approval-steps/{stepId:guid}/due-date")]
    [Authorize(Roles = $"{AppRoles.Administrator},{AppRoles.OnboardingManager}")]
    [ProducesResponseType(typeof(SetApprovalStepDueDateResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SetApprovalStepDueDateResponseDto>> SetStepDueDate(
        Guid stepId,
        [FromBody] SetApprovalStepDueDateRequestDto? request,
        CancellationToken ct = default)
    {
        if (_dueDateService is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Due date service is not configured." });
        }

        if (!TryGetAuthenticatedUserId(out var actorUserId))
        {
            return Unauthorized(new { message = "Authenticated user identity could not be resolved." });
        }

        if (request is null || request.DueDate == default)
        {
            return BadRequest(new { message = "A due date must be selected." });
        }

        var actorName = User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");
        var actorEmail = User?.FindFirstValue(ClaimTypes.Email) ?? User?.FindFirstValue("email");
        var actorRole = User?.FindFirstValue(ClaimTypes.Role) ?? User?.FindFirstValue("role");

        var command = new SetApprovalStepDueDateCommand(
            ApprovalStepId: stepId,
            DueDate: request.DueDate,
            ActorUserId: actorUserId,
            ActorName: actorName,
            ActorEmail: actorEmail,
            ActorRole: actorRole);

        var result = await _dueDateService.SetDueDateAsync(command, ct);

        return result.Outcome switch
        {
            SetApprovalStepDueDateOutcome.Succeeded => Ok(result.Response),
            SetApprovalStepDueDateOutcome.ValidationFailed => BadRequest(new { message = result.Message }),
            SetApprovalStepDueDateOutcome.Conflict => Conflict(new { message = result.Message }),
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
