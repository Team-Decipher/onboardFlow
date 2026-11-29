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

    public ApprovalsController(IApprovalRoutingService routingService)
    {
        _routingService = routingService;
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
        var actorIdRaw = User?.FindFirstValue("userId")
            ?? User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User?.FindFirstValue("sub");
        Guid? actorId = Guid.TryParse(actorIdRaw, out var parsedActorId) ? parsedActorId : null;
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
}
