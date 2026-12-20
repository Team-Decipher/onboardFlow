using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Storage;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Repositories;

/// <summary>
/// Tier 3 data access interface for US-34: Set Approval Due Date.
/// </summary>
public interface IApprovalDueDateRepository
{
    bool IsRelationalDatabase { get; }
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default);
    Task<ApprovalStep?> GetApprovalStepWithDetailsAsync(Guid approvalStepId, CancellationToken ct = default);
    Task<bool> TryConditionalUpdateDueDateAsync(
        Guid approvalStepId,
        Guid expectedRowVersion,
        DateTime newDueDateUtc,
        DateTime utcNow,
        CancellationToken ct = default);
    Task AddAuditEntryAsync(AuditEntry entry, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
