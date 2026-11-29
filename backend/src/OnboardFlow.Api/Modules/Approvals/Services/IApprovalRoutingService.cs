using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.Onboarding.DTOs;

namespace OnboardFlow.Api.Modules.Approvals.Services;

public interface IApprovalRoutingService
{
    Task<RouteDocumentResult> RouteDocumentToReviewerAsync(
        RouteDocumentCommand command,
        CancellationToken ct = default);

    Task EnrichCaseDetailAsync(
        OnboardingCase domainCase,
        OnboardingCaseDetailDto detailDto,
        CancellationToken ct = default);
}
