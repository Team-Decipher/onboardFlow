using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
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
    /// GET /api/cases/{id}
    /// Retrieves full case details by its unique identifier or reference code.
    /// Authorized for Administrator, Onboarding Manager, and Reviewer roles.
    /// </summary>
    [HttpGet("{id}")]
    [Authorize(Roles = $"{AppRoles.Administrator},{AppRoles.OnboardingManager},{AppRoles.Reviewer}")]
    public async Task<ActionResult<CaseDetailDto>> GetCaseById(string id)
    {
        var caseDetail = await _queryService.GetCaseDetailByIdOrReferenceAsync(id);
        if (caseDetail == null)
        {
            return NotFound(new { message = $"Case with ID or Reference '{id}' was not found." });
        }

        return Ok(caseDetail);
    }
}
