using System;
using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Approvals.DTOs;

namespace OnboardFlow.Api.Modules.Approvals.Services;

public interface IApprovalDecisionService
{
    Task<RejectDocumentResult> RejectDocumentAsync(
        Guid targetId,
        Guid reviewerUserId,
        string? reviewerName,
        string? reviewerEmail,
        string? reviewerRole,
        RejectDocumentRequestDto request,
        CancellationToken ct = default);

    Task<ReturnForCorrectionResult> ReturnForCorrectionAsync(
        Guid targetId,
        Guid reviewerUserId,
        string? reviewerName,
        string? reviewerEmail,
        string? reviewerRole,
        ReturnForCorrectionRequestDto request,
        CancellationToken ct = default);

    Task<RejectApprovalStepResult> RejectStepAsync(
        Guid approvalStepId,
        Guid reviewerUserId,
        string? reviewerName,
        string? reviewerEmail,
        string? reviewerRole,
        RejectApprovalStepRequestDto request,
        CancellationToken ct = default);
}
