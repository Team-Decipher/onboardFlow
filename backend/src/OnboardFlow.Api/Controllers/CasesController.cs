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
    /// GET /api/cases?search=&stage=&ownerId=&status=
    /// Searches cases with case-insensitive search by Case ID or Client Name, plus optional Stage, Owner, and Status filters.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<CaseSummaryDto>>> GetCases(
        [FromQuery] string? search = null,
        [FromQuery] string? stage = null,
        [FromQuery] string? ownerId = null,
        [FromQuery] string? status = null)
    {
        var cases = await _queryService.SearchCasesAsync(search, stage, ownerId, status);
        return Ok(cases);
    }

    /// <summary>
    /// GET /api/cases/filters
    /// Returns available dropdown filters for stages, owners, and statuses.
    /// </summary>
    [HttpGet("filters")]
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
    [Authorize(Roles = $"{AppRoles.Administrator},{AppRoles.OnboardingManager},Onboarding Manager,{AppRoles.Reviewer}")]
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
