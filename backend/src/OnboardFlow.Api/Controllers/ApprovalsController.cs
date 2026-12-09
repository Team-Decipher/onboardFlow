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
public sealed class ApprovalsController : ControllerBase
{
    private readonly IApprovalRoutingService _routingService;
    private readonly IReviewerQueueService? _queueService;
    private readonly IApprovalDecisionService? _decisionService;

    public ApprovalsController(
        IApprovalRoutingService routingService,
        IReviewerQueueService? queueService = null,
        IApprovalDecisionService? decisionService = null)
    {
        _routingService = routingService;
        _queueService = queueService;
        _decisionService = decisionService;
    }

    /// <summary>
    /// GET /api/approvals/my-queue
    /// US-27: Lists only Pending approval steps assigned to the authenticated reviewer.
    /// </summary>
    [HttpGet("api/approvals/my-queue")]
    [Authorize(Roles = AppRoles.Reviewer)]
    [ProducesResponseType(typeof(ReviewerQueueResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReviewerQueueResponseDto>> GetMyQueue(
        [FromQuery] string? search = null,
        [FromQuery] string? dueDate = null,
        [FromQuery] bool overdueOnly = false,
        CancellationToken ct = default)
    {
        if (_queueService is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Reviewer queue service is not configured." });
        }

        if (!TryGetAuthenticatedUserId(out var reviewerId))
        {
            return Unauthorized(new { message = "Authenticated reviewer identity could not be resolved." });
        }

        var response = await _queueService.GetMyQueueAsync(
            reviewerId,
            new ReviewerQueueQuery(search, dueDate, overdueOnly),
            ct);

        return Ok(response);
    }

    /// <summary>
    /// GET /api/approvals/my-queue/{approvalStepId}
    /// US-27: Retrieves details for a single Pending approval step assigned to the authenticated reviewer.
    /// </summary>
    [HttpGet("api/approvals/my-queue/{approvalStepId:guid}")]
    [Authorize(Roles = AppRoles.Reviewer)]
    [ProducesResponseType(typeof(ReviewTaskDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReviewTaskDetailDto>> GetMyQueueItem(
        Guid approvalStepId,
        CancellationToken ct = default)
    {
        if (_queueService is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Reviewer queue service is not configured." });
        }

        if (!TryGetAuthenticatedUserId(out var reviewerId))
        {
            return Unauthorized(new { message = "Authenticated reviewer identity could not be resolved." });
        }

        var result = await _queueService.GetMyQueueItemDetailAsync(reviewerId, approvalStepId, ct);

        return result.Outcome switch
        {
            ReviewTaskAccessOutcome.Found => Ok(result.Task),
            ReviewTaskAccessOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { message = result.Message }),
            ReviewTaskAccessOutcome.Conflict => Conflict(new { message = result.Message }),
            _ => NotFound(new { message = result.Message })
        };
    }

    /// <summary>
    /// POST /api/reviews/{documentId}/reject
    /// POST /api/approvals/my-queue/{approvalStepId}/reject
    /// Rejects an assigned document review step with a required rejection comment and records an audit entry.
    /// </summary>
    [HttpPost("api/reviews/{targetId:guid}/reject")]
    [HttpPost("api/approvals/my-queue/{targetId:guid}/reject")]
    [Authorize(Roles = AppRoles.Reviewer)]
    [ProducesResponseType(typeof(RejectDocumentResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RejectDocumentResponseDto>> RejectDocument(
        Guid targetId,
        [FromBody] RejectDocumentRequestDto? request,
        CancellationToken ct = default)
    {
        if (_decisionService is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Approval decision service is not configured." });
        }

        if (!TryGetAuthenticatedUserId(out var reviewerId))
        {
            return Unauthorized(new { message = "Authenticated reviewer identity could not be resolved." });
        }

        var reviewerName = User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");
        var reviewerEmail = User?.FindFirstValue(ClaimTypes.Email) ?? User?.FindFirstValue("email");
        var reviewerRole = User?.FindFirstValue(ClaimTypes.Role) ?? User?.FindFirstValue("role");

        var result = await _decisionService.RejectDocumentAsync(
            targetId,
            reviewerId,
            reviewerName,
            reviewerEmail,
            reviewerRole,
            request ?? new RejectDocumentRequestDto(),
            ct);

        return result.Outcome switch
        {
            ApprovalDecisionOutcome.Succeeded => Ok(result.Data),
            ApprovalDecisionOutcome.ValidationFailed => BadRequest(new { message = result.Message, errors = result.Errors }),
            ApprovalDecisionOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { message = result.Message }),
            ApprovalDecisionOutcome.Conflict => Conflict(new { message = result.Message }),
            _ => NotFound(new { message = result.Message })
        };
    }

    /// <summary>
    /// POST /api/approvals/{approvalStepId}/reject
    /// US-32: Rejects a pending approval step with a required reason, stops the sequential chain, and sets item status to Needs correction.
    /// </summary>
    [HttpPost("api/approvals/{approvalStepId:guid}/reject")]
    [Authorize(Roles = AppRoles.Reviewer)]
    [ProducesResponseType(typeof(RejectApprovalStepResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RejectApprovalStepResponseDto>> RejectApprovalStep(
        Guid approvalStepId,
        [FromBody] RejectApprovalStepRequestDto? request,
        CancellationToken ct = default)
    {
        if (_decisionService is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Approval decision service is not configured." });
        }

        if (!TryGetAuthenticatedUserId(out var reviewerId))
        {
            return Unauthorized(new { message = "Authenticated reviewer identity could not be resolved." });
        }

        var reviewerName = User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");
        var reviewerEmail = User?.FindFirstValue(ClaimTypes.Email) ?? User?.FindFirstValue("email");
        var reviewerRole = User?.FindFirstValue(ClaimTypes.Role) ?? User?.FindFirstValue("role");

        var result = await _decisionService.RejectStepAsync(
            approvalStepId,
            reviewerId,
            reviewerName,
            reviewerEmail,
            reviewerRole,
            request ?? new RejectApprovalStepRequestDto(),
            ct);

        return result.Outcome switch
        {
            ApprovalDecisionOutcome.Succeeded => Ok(result.Data),
            ApprovalDecisionOutcome.ValidationFailed => BadRequest(new { message = result.Message, errors = result.Errors }),
            ApprovalDecisionOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { message = result.Message }),
            ApprovalDecisionOutcome.Conflict => Conflict(new { message = result.Message }),
            _ => NotFound(new { message = result.Message })
        };
    }

    /// <summary>
    /// Returns an assigned document to the client for correction and records the required reason.
    /// </summary>
    [HttpPost("api/reviews/{targetId:guid}/return-for-correction")]
    [HttpPost("api/approvals/my-queue/{targetId:guid}/return-for-correction")]
    [Authorize(Roles = AppRoles.Reviewer)]
    [ProducesResponseType(typeof(ReturnForCorrectionResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReturnForCorrectionResponseDto>> ReturnForCorrection(
        Guid targetId,
        [FromBody] ReturnForCorrectionRequestDto? request,
        CancellationToken ct = default)
    {
        if (_decisionService is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Approval decision service is not configured." });
        }

        if (!TryGetAuthenticatedUserId(out var reviewerId))
        {
            return Unauthorized(new { message = "Authenticated reviewer identity could not be resolved." });
        }

        var reviewerName = User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");
        var reviewerEmail = User?.FindFirstValue(ClaimTypes.Email) ?? User?.FindFirstValue("email");
        var reviewerRole = User?.FindFirstValue(ClaimTypes.Role) ?? User?.FindFirstValue("role");

        var result = await _decisionService.ReturnForCorrectionAsync(
            targetId,
            reviewerId,
            reviewerName,
            reviewerEmail,
            reviewerRole,
            request ?? new ReturnForCorrectionRequestDto(),
            ct);

        return result.Outcome switch
        {
            ApprovalDecisionOutcome.Succeeded => Ok(result.Data),
            ApprovalDecisionOutcome.ValidationFailed => BadRequest(new { message = result.Message, errors = result.Errors }),
            ApprovalDecisionOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { message = result.Message }),
            ApprovalDecisionOutcome.Conflict => Conflict(new { message = result.Message }),
            _ => NotFound(new { message = result.Message })
        };
    }

    /// <summary>
    /// POST /api/cases/{caseId}/items/{itemId}/route
    /// Routes an uploaded document on a checklist item to its assigned reviewer (or returns a clear warning if unassigned).
    /// </summary>
    [HttpPost("api/cases/{caseId:guid}/items/{itemId:guid}/route")]
    [HttpPost("api/onboarding/cases/{caseId:guid}/items/{itemId:guid}/route")]
    [Authorize(Roles = $"{AppRoles.Administrator},{AppRoles.OnboardingManager}")]
    [ProducesResponseType(typeof(RouteDocumentResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RouteDocumentResponseDto>> RouteDocumentToReviewer(
        Guid caseId,
        Guid itemId,
        [FromQuery] Guid? documentId = null,
        [FromQuery] Guid? documentVersionId = null,
        CancellationToken ct = default)
    {
        Guid? actorId = TryGetAuthenticatedUserId(out var parsedActorId) ? parsedActorId : null;
        var actorName = User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");
        var actorEmail = User?.FindFirstValue(ClaimTypes.Email) ?? User?.FindFirstValue("email");
        var actorRole = User?.FindFirstValue(ClaimTypes.Role) ?? User?.FindFirstValue("role");

        var command = new RouteDocumentCommand(
            CaseId: caseId,
            ChecklistItemId: itemId,
            DocumentId: documentId,
            DocumentVersionId: documentVersionId,
            ActorId: actorId,
            ActorName: actorName,
            ActorEmail: actorEmail,
            ActorRole: actorRole);

        var result = await _routingService.RouteDocumentToReviewerAsync(command, ct);

        if (!result.Found)
        {
            return NotFound(new { message = result.Warning });
        }

        if (!result.HasDocument)
        {
            return BadRequest(new RouteDocumentResponseDto
            {
                Routed = false,
                Status = result.Status,
                ApprovalStep = null,
                Warning = result.Warning,
                AlreadyRouted = false
            });
        }

        return Ok(new RouteDocumentResponseDto
        {
            Routed = result.Routed,
            Status = result.Status,
            ApprovalStep = result.ApprovalStep,
            Warning = result.Warning,
            AlreadyRouted = result.AlreadyRouted
        });
    }

    private bool TryGetAuthenticatedUserId(out Guid userId)
    {
        var raw = User?.FindFirstValue("userId")
            ?? User?.FindFirstValue("sub")
            ?? User?.FindFirstValue(ClaimTypes.NameIdentifier);

        return Guid.TryParse(raw, out userId);
    }
}
