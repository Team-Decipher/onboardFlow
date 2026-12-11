using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Cases.Repositories;

public class CaseRepository : ICaseRepository
{
    private readonly AppDbContext _context;

    public CaseRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<OnboardingCase>> GetCasesAsync()
    {
        return await _context.OnboardingCases
            .Include(c => c.ClientOrganisation)
            .Include(c => c.OwnerUser)
            .Include(c => c.ClientType)
                .ThenInclude(t => t!.DefaultChecklistTemplate)
            .Include(c => c.Items)
                .ThenInclude(i => i.AssignedReviewer)
            .OrderByDescending(c => c.CreatedAtUtc)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<IReadOnlyList<OnboardingCase>> GetCasesByClientOrganisationAsync(Guid clientOrganisationId)
    {
        return await _context.OnboardingCases
            .Where(c => c.ClientOrganisationId == clientOrganisationId)
            .Include(c => c.ClientOrganisation)
            .Include(c => c.OwnerUser)
            .Include(c => c.ClientType)
                .ThenInclude(t => t!.DefaultChecklistTemplate)
            .Include(c => c.Items)
                .ThenInclude(i => i.AssignedReviewer)
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenBy(c => c.Id)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<OnboardingCase?> GetLatestCaseForClientOrganisationAsync(Guid clientOrganisationId)
    {
        return await _context.OnboardingCases
            .Where(c => c.ClientOrganisationId == clientOrganisationId)
            .Include(c => c.ClientOrganisation)
            .Include(c => c.OwnerUser)
            .Include(c => c.ClientType)
                .ThenInclude(t => t!.DefaultChecklistTemplate)
            .Include(c => c.Items)
                .ThenInclude(i => i.AssignedReviewer)
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenBy(c => c.Id)
            .AsNoTracking()
            .FirstOrDefaultAsync();
    }

    public async Task<OnboardingCase?> GetCaseByIdAsync(Guid id)
    {
        return await _context.OnboardingCases
            .Include(c => c.ClientOrganisation)
            .Include(c => c.OwnerUser)
            .Include(c => c.ClientType)
                .ThenInclude(t => t!.DefaultChecklistTemplate)
            .Include(c => c.Items)
                .ThenInclude(i => i.AssignedReviewer)
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id);
    }

    public async Task<OnboardingCase?> GetCaseByIdOrReferenceAsync(string idOrRef)
    {
        if (string.IsNullOrWhiteSpace(idOrRef))
            return null;

        var query = _context.OnboardingCases
            .Include(c => c.ClientOrganisation)
            .Include(c => c.OwnerUser)
            .Include(c => c.ClientType)
                .ThenInclude(t => t!.DefaultChecklistTemplate)
            .Include(c => c.Items)
                .ThenInclude(i => i.AssignedReviewer)
            .AsNoTracking();

        if (Guid.TryParse(idOrRef, out var guid))
        {
            var match = await query.FirstOrDefaultAsync(c => c.Id == guid);
            if (match != null) return match;
        }

        var normalized = idOrRef.Trim();
        var byRef = await query
            .Where(c => c.ReferenceCode == normalized || c.ReferenceCode.ToLower() == normalized.ToLower())
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenBy(c => c.Id)
            .FirstOrDefaultAsync();
        if (byRef != null) return byRef;

        return await query
            .Where(c => c.ClientOrganisation != null &&
                (c.ClientOrganisation.Name == normalized || c.ClientOrganisation.Name.ToLower() == normalized.ToLower()))
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenBy(c => c.Id)
            .FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<User>> GetCaseOwnersAsync()
    {
        var ownerIds = await _context.OnboardingCases
            .Select(c => c.OwnerUserId)
            .Distinct()
            .ToListAsync();

        return await _context.Users
            .Where(u => ownerIds.Contains(u.Id))
            .OrderBy(u => u.FullName)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<User?> GetUserByIdAsync(Guid userId)
    {
        return await _context.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId);
    }

    public async Task<IReadOnlyList<ClientType>> GetClientTypesAsync()
    {
        return await _context.ClientTypes
            .OrderBy(t => t.Name)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<IReadOnlyList<ApprovalStep>> GetApprovalStepsForCaseAsync(Guid caseId)
    {
        return await _context.ApprovalSteps
            .Include(s => s.Reviewer)
            .Include(s => s.CaseChecklistItem)
            .Where(s => s.OnboardingCaseId == caseId)
            .OrderBy(s => s.SequenceOrder)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<IReadOnlyList<AuditEntry>> GetAuditLogsForCaseAsync(Guid caseId, string referenceCode)
    {
        var caseIdStr = caseId.ToString();
        return await _context.AuditLogs
            .AsNoTracking()
            .Where(a => a.RelatedCaseId == caseId ||
                        (a.TargetEntity == "OnboardingCase" && a.TargetId == caseIdStr) ||
                        (!string.IsNullOrEmpty(referenceCode) && a.Details.Contains(referenceCode)))
            .OrderByDescending(a => a.TimestampUtc)
            .Take(10)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<AuditEntry>> GetClientAuditLogsForCaseAsync(Guid caseId)
    {
        var caseIdStr = caseId.ToString();
        return await _context.AuditLogs
            .AsNoTracking()
            .Where(a => a.RelatedCaseId == caseId ||
                        (a.TargetEntity == "OnboardingCase" && a.TargetId == caseIdStr))
            .OrderByDescending(a => a.TimestampUtc)
            .Take(20)
            .ToListAsync();
    }
}
