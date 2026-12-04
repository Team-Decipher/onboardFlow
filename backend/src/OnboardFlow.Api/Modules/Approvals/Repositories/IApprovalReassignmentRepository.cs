using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Repositories;

/// <summary>
/// Tier 3 data access interface for US-33: Reassign Reviewer.
/// </summary>
public interface IApprovalReassignmentRepository
{
    Task<ApprovalStep?> GetApprovalStepWithDetailsAsync(Guid approvalStepId, CancellationToken ct = default);
    Task<User?> GetUserByIdAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<User>> GetActiveReviewersAsync(CancellationToken ct = default);
    Task AddAuditEntryAsync(AuditEntry entry, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
