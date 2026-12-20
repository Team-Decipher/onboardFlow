using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Approvals.DTOs;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Tier 2 business logic interface for US-34: Set Approval Due Date.
/// </summary>
public interface IApprovalDueDateService
{
    Task<SetApprovalStepDueDateResult> SetDueDateAsync(
        SetApprovalStepDueDateCommand command,
        CancellationToken ct = default);
}
