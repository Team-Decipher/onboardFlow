using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Approvals.DTOs;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Tier 2 business logic interface for US-33: Reassign Reviewer.
/// </summary>
public interface IApprovalReassignmentService
{
    Task<IReadOnlyList<ActiveReviewerOptionDto>> GetActiveReviewersAsync(CancellationToken ct = default);

    Task<ReassignReviewerResult> ReassignReviewerAsync(
        ReassignReviewerCommand command,
        CancellationToken ct = default);
}
