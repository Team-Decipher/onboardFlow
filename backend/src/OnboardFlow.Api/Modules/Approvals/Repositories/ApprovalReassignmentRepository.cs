using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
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

    public async Task<ApprovalStep?> GetApprovalStepWithDetailsAsync(Guid approvalStepId, CancellationToken ct = default)
    {
        return await _context.ApprovalSteps
            .Include(s => s.Reviewer)
            .Include(s => s.CaseChecklistItem)
            .Include(s => s.OnboardingCase)
            .FirstOrDefaultAsync(s => s.Id == approvalStepId, ct);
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
