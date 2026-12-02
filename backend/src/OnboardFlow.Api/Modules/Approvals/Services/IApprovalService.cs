using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Approvals.DTOs;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Tier 2 business service for approval step decisions (US-28+).
/// </summary>
public interface IApprovalService
{
    Task<ApproveStepResult> ApproveStepAsync(
        ApproveStepCommand command,
        CancellationToken ct = default);
}
