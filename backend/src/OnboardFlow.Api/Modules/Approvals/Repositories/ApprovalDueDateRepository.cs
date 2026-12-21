using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Repositories;

/// <summary>
/// Tier 3 data access implementation for US-34: Set Approval Due Date.
/// </summary>
public sealed class ApprovalDueDateRepository : IApprovalDueDateRepository
{
    private readonly AppDbContext _context;

    public ApprovalDueDateRepository(AppDbContext context)
    {
        _context = context;
    }

    public bool IsRelationalDatabase => _context.Database.IsRelational();

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default)
        => _context.Database.BeginTransactionAsync(ct);

    public async Task<ApprovalStep?> GetApprovalStepWithDetailsAsync(Guid approvalStepId, CancellationToken ct = default)
    {
        return await _context.ApprovalSteps
            .Include(s => s.CaseChecklistItem)
            .Include(s => s.OnboardingCase)
            .FirstOrDefaultAsync(s => s.Id == approvalStepId, ct);
    }

    public async Task<bool> TryConditionalUpdateDueDateAsync(
        Guid approvalStepId,
        Guid expectedRowVersion,
        DateTime newDueDateUtc,
        DateTime utcNow,
        CancellationToken ct = default)
    {
        var newRowVersion = Guid.NewGuid();
        var affectedRows = await _context.ApprovalSteps
            .Where(s => s.Id == approvalStepId
                && s.Status == ApprovalStepStatus.Pending
                && s.RowVersion == expectedRowVersion)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.DueDate, newDueDateUtc)
                .SetProperty(s => s.UpdatedAtUtc, utcNow)
                .SetProperty(s => s.RowVersion, newRowVersion), ct);

        return affectedRows > 0;
    }

    public async Task AddAuditEntryAsync(AuditEntry entry, CancellationToken ct = default)
    {
        await _context.AuditLogs.AddAsync(entry, ct);
    }

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        await _context.SaveChangesAsync(ct);
    }
}
