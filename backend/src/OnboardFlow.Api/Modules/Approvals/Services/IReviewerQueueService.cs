using System;
using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Approvals.DTOs;

namespace OnboardFlow.Api.Modules.Approvals.Services;

public interface IReviewerQueueService
{
    Task<ReviewerQueueResponseDto> GetMyQueueAsync(
        Guid reviewerUserId,
        ReviewerQueueQuery query,
        CancellationToken ct = default);

    Task<ReviewTaskDetailResult> GetMyQueueItemDetailAsync(
        Guid reviewerUserId,
        Guid approvalStepId,
        CancellationToken ct = default);
}
