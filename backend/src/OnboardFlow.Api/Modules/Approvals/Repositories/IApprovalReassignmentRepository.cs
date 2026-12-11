using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Storage;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Repositories;

/// <summary>
/// Tier 3 data access interface for US-33: Reassign Reviewer.
/// </summary>
public interface IApprovalReassignmentRepository
{
    bool IsRelationalDatabase { get; }
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default);
    Task<ApprovalStep?> GetApprovalStepWithDetailsAsync(Guid approvalStepId, CancellationToken ct = default);
    Task<bool> TryConditionalReassignStepAsync(
        Guid approvalStepId,
        Guid expectedPreviousReviewerId,
        Guid newReviewerId,
        DateTime utcNow,
        CancellationToken ct = default,
        Guid? expectedRowVersion = null);
    Task UpdateChecklistItemReviewerAsync(
        Guid checklistItemId,
        Guid newReviewerId,
        string newReviewerName,
        DateTime utcNow,
        CancellationToken ct = default);
    Task<User?> GetUserByIdAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<User>> GetActiveReviewersAsync(CancellationToken ct = default);
    Task AddAuditEntryAsync(AuditEntry entry, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
