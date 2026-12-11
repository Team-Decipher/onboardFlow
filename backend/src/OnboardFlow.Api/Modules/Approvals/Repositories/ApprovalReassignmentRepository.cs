using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Repositories;

/// <summary>
/// Tier 3 data access implementation for US-33: Reassign Reviewer.
/// </summary>
public sealed class ApprovalReassignmentRepository : IApprovalReassignmentRepository
{
    private readonly AppDbContext _context;

    public ApprovalReassignmentRepository(AppDbContext context)
    {
        _context = context;
    }

    public bool IsRelationalDatabase => _context.Database.IsRelational();

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default)
        => _context.Database.BeginTransactionAsync(ct);

    public async Task<ApprovalStep?> GetApprovalStepWithDetailsAsync(Guid approvalStepId, CancellationToken ct = default)
    {
        return await _context.ApprovalSteps
            .Include(s => s.Reviewer)
            .Include(s => s.CaseChecklistItem)
            .Include(s => s.OnboardingCase)
            .FirstOrDefaultAsync(s => s.Id == approvalStepId, ct);
    }

    public async Task<bool> TryConditionalReassignStepAsync(
        Guid approvalStepId,
        Guid expectedPreviousReviewerId,
        Guid newReviewerId,
        DateTime utcNow,
        CancellationToken ct = default,
        Guid? expectedRowVersion = null)
    {
        var newRowVersion = Guid.NewGuid();
        var query = _context.ApprovalSteps
            .Where(s => s.Id == approvalStepId
                && s.Status == ApprovalStepStatus.Pending
                && s.ReviewerId == expectedPreviousReviewerId);

        if (expectedRowVersion.HasValue)
        {
            query = query.Where(s => s.RowVersion == expectedRowVersion.Value);
        }

        var affectedRows = await query
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.ReviewerId, newReviewerId)
                .SetProperty(s => s.UpdatedAtUtc, utcNow)
                .SetProperty(s => s.RowVersion, newRowVersion), ct);

        return affectedRows > 0;
    }

    public async Task UpdateChecklistItemReviewerAsync(
        Guid checklistItemId,
        Guid newReviewerId,
        string newReviewerName,
        DateTime utcNow,
        CancellationToken ct = default)
    {
        await _context.OnboardingCaseItems
            .Where(i => i.Id == checklistItemId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(i => i.AssignedReviewerId, newReviewerId)
                .SetProperty(i => i.ReviewerName, newReviewerName)
                .SetProperty(i => i.UpdatedAtUtc, utcNow), ct);
    }

    public async Task<User?> GetUserByIdAsync(Guid userId, CancellationToken ct = default)
    {
        return await _context.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);
    }

    public async Task<IReadOnlyList<User>> GetActiveReviewersAsync(CancellationToken ct = default)
    {
        return await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive && u.Role == AppRoles.Reviewer)
            .OrderBy(u => u.FullName)
            .ToListAsync(ct);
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
