using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Modules.Cases.DTOs;
using OnboardFlow.Api.Modules.Cases.Services;

namespace OnboardFlow.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class CasesController : ControllerBase
{
    private readonly ICaseQueryService _queryService;

    public CasesController(ICaseQueryService queryService)
    {
        _queryService = queryService;
    }

    /// <summary>
    /// GET /api/cases?search=&stage=&ownerId=&status=&clientType=
    /// Searches cases with case-insensitive search by Case ID or Client Name, plus optional Stage, Owner, Status, and Client Type filters.
    /// </summary>
    [HttpGet]
    [Authorize(Roles = $"{AppRoles.Administrator},{AppRoles.OnboardingManager}")]
    public async Task<ActionResult<IEnumerable<CaseSummaryDto>>> GetCases(
        [FromQuery] string? search = null,
        [FromQuery] string? stage = null,
        [FromQuery] string? ownerId = null,
        [FromQuery] string? status = null,
        [FromQuery] string? clientType = null)
    {
        var cases = await _queryService.SearchCasesAsync(search, stage, ownerId, status, clientType);
        return Ok(cases);
    }

    /// <summary>
    /// GET /api/cases/filters
    /// Returns available dropdown filters for stages, owners, client types, and statuses.
    /// </summary>
    [HttpGet("filters")]
    [Authorize(Roles = $"{AppRoles.Administrator},{AppRoles.OnboardingManager}")]
    public async Task<ActionResult<CaseFilterOptionsDto>> GetFilters()
    {
        var filters = await _queryService.GetFilterOptionsAsync();
        return Ok(filters);
    }

    /// <summary>
    /// GET /api/cases/my
    /// US-61: Retrieves the authenticated Client user's own onboarding case details scoped by clientId/clientOrganisationId claim.
    /// </summary>
    [HttpGet("my")]
    [Authorize(Roles = AppRoles.Client)]
    [ProducesResponseType(typeof(CaseDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CaseDetailDto>> GetMyCase()
    {
        if (!TryResolveClientOrganisationId(out var clientOrgId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Forbidden: Client organisation scope could not be resolved from your token."
            });
        }

        var caseDetail = await _queryService.GetMyCaseDetailAsync(clientOrgId);
        if (caseDetail == null)
        {
            return NotFound(new { message = "No onboarding case was found for your client organisation." });
        }

        return Ok(caseDetail);
    }

    /// <summary>
    /// GET /api/cases/my/list
    /// US-61: Retrieves all onboarding case summaries belonging to the authenticated Client user's organisation.
    /// </summary>
    [HttpGet("my/list")]
    [Authorize(Roles = AppRoles.Client)]
    [ProducesResponseType(typeof(IEnumerable<CaseSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IEnumerable<CaseSummaryDto>>> GetMyCases(
        [FromQuery] string? search = null,
        [FromQuery] string? status = null)
    {
        if (!TryResolveClientOrganisationId(out var clientOrgId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Forbidden: Client organisation scope could not be resolved from your token."
            });
        }

        var cases = await _queryService.GetMyCasesAsync(clientOrgId, search, status);
        return Ok(cases);
    }

    /// <summary>
    /// GET /api/cases/{id}
    /// Retrieves full case details by its unique identifier or reference code.
    /// Authorized for Administrator, Onboarding Manager, Reviewer, and Client (scoped to own clientId) roles.
    /// </summary>
    [HttpGet("{id}")]
    [Authorize(Roles = $"{AppRoles.Administrator},{AppRoles.OnboardingManager},{AppRoles.Reviewer},{AppRoles.Client}")]
    public async Task<ActionResult<CaseDetailDto>> GetCaseById(string id)
    {
        var isClient = User.IsInRole(AppRoles.Client);
        Guid clientOrgId = Guid.Empty;
        if (isClient && !TryResolveClientOrganisationId(out clientOrgId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Forbidden: You are not authorized to view cases outside your own client organisation."
            });
        }

        var caseDetail = await _queryService.GetCaseDetailByIdOrReferenceAsync(id);
        if (caseDetail == null)
        {
            return NotFound(new { message = $"Case with ID or Reference '{id}' was not found." });
        }

        if (isClient && caseDetail.ClientOrganisationId != clientOrgId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Forbidden: You are not authorized to view cases outside your own client organisation."
            });
        }

        return Ok(caseDetail);
    }

    private bool TryResolveClientOrganisationId(out Guid clientOrgId)
    {
        var raw = User?.FindFirstValue("clientId")
            ?? User?.FindFirstValue("clientOrganisationId");

        return Guid.TryParse(raw, out clientOrgId) && clientOrgId != Guid.Empty;
    }
}
