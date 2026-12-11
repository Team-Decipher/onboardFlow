using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Cases.DTOs;

namespace OnboardFlow.Api.Modules.Cases.Services;

public interface ICaseQueryService
{
    Task<IReadOnlyList<CaseSummaryDto>> SearchCasesAsync(string? search, string? stage, string? ownerId, string? status, string? clientType = null);
    Task<IReadOnlyList<CaseSummaryDto>> GetMyCasesAsync(Guid clientOrganisationId, string? search = null, string? status = null);
    Task<CaseFilterOptionsDto> GetFilterOptionsAsync();
    Task<CaseSummaryDto?> GetCaseSummaryByIdAsync(Guid id);
    Task<CaseDetailDto?> GetCaseDetailByIdAsync(Guid id);
    Task<CaseDetailDto?> GetCaseDetailByIdOrReferenceAsync(string idOrRef, bool isClientView = false);
    Task<CaseDetailDto?> GetMyCaseDetailAsync(Guid clientOrganisationId);
    Task<Guid?> ResolveCurrentClientOrganisationIdAsync(Guid userId);
}
