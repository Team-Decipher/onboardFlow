using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Cases.Repositories;

public interface ICaseRepository
{
    Task<IReadOnlyList<OnboardingCase>> GetCasesAsync();
    Task<IReadOnlyList<OnboardingCase>> GetCasesByClientOrganisationAsync(Guid clientOrganisationId);
    Task<OnboardingCase?> GetLatestCaseForClientOrganisationAsync(Guid clientOrganisationId);
    Task<OnboardingCase?> GetCaseByIdAsync(Guid id);
    Task<OnboardingCase?> GetCaseByIdOrReferenceAsync(string idOrRef);
    Task<IReadOnlyList<User>> GetCaseOwnersAsync();
    Task<User?> GetUserByIdAsync(Guid userId);
    Task<IReadOnlyList<ClientType>> GetClientTypesAsync();
    Task<IReadOnlyList<ApprovalStep>> GetApprovalStepsForCaseAsync(Guid caseId);
    Task<IReadOnlyList<AuditEntry>> GetAuditLogsForCaseAsync(Guid caseId, string referenceCode);
    Task<IReadOnlyList<AuditEntry>> GetClientAuditLogsForCaseAsync(Guid caseId);
}
