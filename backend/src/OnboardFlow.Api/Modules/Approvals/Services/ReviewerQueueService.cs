using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Documents.Contracts;
using OnboardFlow.Api.Modules.Onboarding.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Application service implementing US-27: View Assigned Documents for reviewers.
/// </summary>
public sealed class ReviewerQueueService : IReviewerQueueService
{
    private const string UnavailableTaskMessage =
        "This review task is no longer available or assigned to you. Refresh your queue.";

    private readonly AppDbContext _context;
    private readonly IDocumentReader? _documentReader;
    private readonly TimeProvider _timeProvider;

    public ReviewerQueueService(
        AppDbContext context,
        IDocumentReader? documentReader = null,
        TimeProvider? timeProvider = null)
    {
        _context = context;
        _documentReader = documentReader;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ReviewerQueueResponseDto> GetMyQueueAsync(
        Guid reviewerUserId,
        ReviewerQueueQuery query,
        CancellationToken ct = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var todayUtc = utcNow.Date;
        var diffFromMonday = ((int)todayUtc.DayOfWeek + 6) % 7;
        var weekStartUtc = todayUtc.AddDays(-diffFromMonday);

        var pendingSteps = await _context.ApprovalSteps
            .AsNoTracking()
            .Include(s => s.CaseChecklistItem)
            .Include(s => s.OnboardingCase)
                .ThenInclude(c => c!.ClientOrganisation)
            .Include(s => s.OnboardingCase)
                .ThenInclude(c => c!.OwnerUser)
            .Where(s => s.ReviewerId == reviewerUserId && s.Status == ApprovalStepStatus.Pending)
            .ToListAsync(ct);

        var completedThisWeekCount = await _context.ApprovalSteps
            .AsNoTracking()
            .Where(s => s.ReviewerId == reviewerUserId
                && (s.Status == ApprovalStepStatus.Approved || s.Status == ApprovalStepStatus.Rejected)
                && (s.ReviewedAtUtc ?? s.UpdatedAtUtc ?? s.CreatedAtUtc) >= weekStartUtc)
            .CountAsync(ct);

        var metadataLookup = await LoadDocumentMetadataAsync(pendingSteps, ct);
        var uploaderNames = await LoadUploaderNamesAsync(metadataLookup.Values, ct);

        var allItems = pendingSteps
            .Select(step => MapQueueItem(step, todayUtc, metadataLookup, uploaderNames))
            .ToList();

        var summary = BuildSummary(allItems, todayUtc, completedThisWeekCount);
        var filteredItems = ApplyFilters(allItems, query, todayUtc)
            .OrderByDescending(i => i.IsOverdue)
            .ThenBy(i => i.DueDate.HasValue ? 0 : 1)
            .ThenBy(i => i.DueDate)
            .ThenBy(i => i.UploadedAt)
            .ToList();

        return new ReviewerQueueResponseDto
        {
            Summary = summary,
            Items = filteredItems
        };
    }

    public async Task<ReviewTaskDetailResult> GetMyQueueItemDetailAsync(
        Guid reviewerUserId,
        Guid approvalStepId,
        CancellationToken ct = default)
    {
        var step = await _context.ApprovalSteps
            .AsNoTracking()
            .Include(s => s.CaseChecklistItem)
            .Include(s => s.OnboardingCase)
                .ThenInclude(c => c!.ClientOrganisation)
            .Include(s => s.OnboardingCase)
                .ThenInclude(c => c!.OwnerUser)
            .Include(s => s.Reviewer)
            .FirstOrDefaultAsync(s => s.Id == approvalStepId, ct);

        if (step is null)
        {
            return new ReviewTaskDetailResult
            {
                Outcome = ReviewTaskAccessOutcome.NotFound,
                Message = UnavailableTaskMessage
            };
        }

        if (step.ReviewerId != reviewerUserId)
        {
            return new ReviewTaskDetailResult
            {
                Outcome = ReviewTaskAccessOutcome.Forbidden,
                Message = "You do not have permission to view this review task."
            };
        }

        if (step.Status != ApprovalStepStatus.Pending)
        {
            return new ReviewTaskDetailResult
            {
                Outcome = ReviewTaskAccessOutcome.Conflict,
                Message = UnavailableTaskMessage
            };
        }

        var todayUtc = _timeProvider.GetUtcNow().UtcDateTime.Date;
        var metadataLookup = await LoadDocumentMetadataAsync([step], ct);
        var uploaderNames = await LoadUploaderNamesAsync(metadataLookup.Values, ct);

        var siblingSteps = await _context.ApprovalSteps
            .AsNoTracking()
            .Where(s => s.CaseChecklistItemId == step.CaseChecklistItemId
                && (!step.DocumentVersionId.HasValue || s.DocumentVersionId == step.DocumentVersionId)
                && s.Status != ApprovalStepStatus.Reassigned
                && s.Status != ApprovalStepStatus.Skipped
                && s.Status != ApprovalStepStatus.Cancelled)
            .OrderBy(s => s.SequenceOrder)
            .Select(s => new { s.Id, s.SequenceOrder, s.StepName })
            .ToListAsync(ct);

        var configuredSequence = await ApprovalSequenceResolver.ResolveConfiguredSequenceAsync(
            _context,
            step.CaseChecklistItem,
            step.OnboardingCase,
            ct);

        var positionIndex = siblingSteps.FindIndex(s => s.Id == step.Id);
        var stepNumber = step.SequenceOrder > 0
            ? step.SequenceOrder
            : (positionIndex >= 0 ? positionIndex + 1 : 1);
        var totalSteps = Math.Max(
            1,
            Math.Max(
                configuredSequence.Count,
                Math.Max(step.TotalSteps, Math.Max(siblingSteps.Count, stepNumber))));

        var baseItem = MapQueueItem(step, todayUtc, metadataLookup, uploaderNames);
        var configuredCurrent = configuredSequence.FirstOrDefault(s => s.SequenceOrder == stepNumber);
        var stepName = !string.IsNullOrWhiteSpace(step.StepName)
            ? step.StepName
            : !string.IsNullOrWhiteSpace(configuredCurrent?.StepName)
                ? configuredCurrent.StepName
                : baseItem.StageName;

        var configuredNext = configuredSequence.FirstOrDefault(s => s.SequenceOrder == stepNumber + 1);
        var siblingNext = siblingSteps.FirstOrDefault(s => s.SequenceOrder == stepNumber + 1 && !string.IsNullOrWhiteSpace(s.StepName));
        string? nextStepName = !string.IsNullOrWhiteSpace(configuredNext?.StepName)
            ? configuredNext.StepName
            : siblingNext?.StepName;

        var assignedReviewerName = step.Reviewer?.FullName
            ?? step.CaseChecklistItem?.ReviewerName
            ?? "Assigned reviewer";

        var detail = new ReviewTaskDetailDto
        {
            ApprovalStepId = baseItem.ApprovalStepId,
            CaseId = baseItem.CaseId,
            CaseCode = baseItem.CaseCode,
            ClientOrganisationName = baseItem.ClientOrganisationName,
            ChecklistItemId = baseItem.ChecklistItemId,
            ChecklistItemName = baseItem.ChecklistItemName,
            DocumentId = baseItem.DocumentId,
            DocumentVersionId = baseItem.DocumentVersionId,
            FileName = baseItem.FileName,
            VersionNumber = baseItem.VersionNumber,
            UploadedAt = baseItem.UploadedAt,
            UploadedByName = baseItem.UploadedByName,
            StageName = stepName,
            StepName = stepName,
            NextStepName = nextStepName,
            StepNumber = stepNumber,
            TotalSteps = totalSteps,
            AssignedReviewerName = assignedReviewerName,
            DueDate = baseItem.DueDate,
            IsOverdue = baseItem.IsOverdue,
            Status = baseItem.Status,
            ChecklistItemStatus = step.CaseChecklistItem?.Status ?? baseItem.Status,
            ChecklistInstructions = BuildChecklistInstructions(
                baseItem.ChecklistItemName,
                baseItem.ClientOrganisationName,
                stepName)
        };

        return new ReviewTaskDetailResult
        {
            Outcome = ReviewTaskAccessOutcome.Found,
            Task = detail
        };
    }

    private async Task<Dictionary<Guid, DocumentMetadataDto>> LoadDocumentMetadataAsync(
        IReadOnlyList<ApprovalStep> steps,
        CancellationToken ct)
    {
        var result = new Dictionary<Guid, DocumentMetadataDto>();
        if (_documentReader is null || steps.Count == 0)
        {
            return result;
        }

        var versionIds = steps
            .Where(s => s.DocumentVersionId.HasValue && s.DocumentVersionId.Value != Guid.Empty)
            .Select(s => s.DocumentVersionId!.Value)
            .Distinct()
            .ToList();

        var versionsById = await _documentReader.GetDocumentVersionsByIdsAsync(versionIds, ct);

        var docIds = steps
            .Where(s => s.DocumentId.HasValue && s.DocumentId.Value != Guid.Empty)
            .Select(s => s.DocumentId!.Value)
            .Distinct()
            .ToList();

        var docsById = await _documentReader.GetDocumentsByIdsAsync(docIds, ct);

        foreach (var step in steps)
        {
            if (step.DocumentVersionId.HasValue
                && versionsById.TryGetValue(step.DocumentVersionId.Value, out var byVersion))
            {
                result[step.Id] = byVersion;
                continue;
            }

            if (step.DocumentId.HasValue
                && docsById.TryGetValue(step.DocumentId.Value, out var byDoc))
            {
                result[step.Id] = byDoc;
                continue;
            }

            var byItem = await _documentReader.GetDocumentForItemAsync(
                step.OnboardingCaseId,
                step.CaseChecklistItemId,
                ct);

            if (byItem is not null)
            {
                result[step.Id] = byItem;
            }
        }

        return result;
    }

    private async Task<Dictionary<Guid, string>> LoadUploaderNamesAsync(
        IEnumerable<DocumentMetadataDto> docs,
        CancellationToken ct)
    {
        var userIds = docs
            .Select(d => d.UploadedBy)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (userIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        return await _context.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    private static ReviewerQueueItemDto MapQueueItem(
        ApprovalStep step,
        DateTime todayUtc,
        IReadOnlyDictionary<Guid, DocumentMetadataDto> metadataLookup,
        IReadOnlyDictionary<Guid, string> uploaderNames)
    {
        var item = step.CaseChecklistItem;
        var onboardingCase = step.OnboardingCase;

        metadataLookup.TryGetValue(step.Id, out var docMeta);

        var checklistItemName = !string.IsNullOrWhiteSpace(item?.DocumentName)
            ? item.DocumentName
            : "Document review item";

        var dueDate = step.DueDate ?? item?.DueDate;
        var isOverdue = dueDate.HasValue && dueDate.Value.Date < todayUtc;
        var stageName = !string.IsNullOrWhiteSpace(step.StepName)
            ? step.StepName
            : ResolveStageName(item, checklistItemName);

        var fileName = !string.IsNullOrWhiteSpace(docMeta?.FileName)
            ? docMeta.FileName
            : !string.IsNullOrWhiteSpace(item?.UploadedFileName)
                ? item.UploadedFileName
                : BuildFallbackFileName(checklistItemName);

        var versionNumber = step.DocumentVersionNumber > 0
            ? step.DocumentVersionNumber
            : (docMeta?.CurrentVersionNumber ?? 1);

        var uploadedAt = docMeta?.UploadedAt
            ?? item?.UpdatedAtUtc
            ?? item?.CreatedAtUtc
            ?? step.CreatedAtUtc;

        var uploadedByName = docMeta is not null && uploaderNames.TryGetValue(docMeta.UploadedBy, out var userName)
            ? userName
            : onboardingCase?.ClientOrganisation?.ContactName
                ?? onboardingCase?.OwnerUser?.FullName
                ?? "Client submission";

        return new ReviewerQueueItemDto
        {
            ApprovalStepId = step.Id,
            CaseId = step.OnboardingCaseId,
            CaseCode = onboardingCase?.ReferenceCode ?? string.Empty,
            ClientOrganisationName = onboardingCase?.ClientOrganisation?.Name ?? "Unknown client",
            ChecklistItemId = step.CaseChecklistItemId,
            ChecklistItemName = checklistItemName,
            DocumentId = step.DocumentId ?? docMeta?.DocumentId,
            DocumentVersionId = step.DocumentVersionId ?? docMeta?.CurrentVersionId,
            FileName = fileName,
            VersionNumber = versionNumber,
            StageName = stageName,
            StepName = stageName,
            SequenceOrder = step.SequenceOrder,
            TotalSteps = Math.Max(1, step.TotalSteps),
            UploadedAt = uploadedAt,
            UploadedByName = uploadedByName,
            DueDate = dueDate,
            IsOverdue = isOverdue,
            Status = isOverdue ? "Overdue" : "In review"
        };
    }

    private static ReviewerQueueSummaryDto BuildSummary(
        IReadOnlyList<ReviewerQueueItemDto> items,
        DateTime todayUtc,
        int completedThisWeekCount)
    {
        var dueTodayCount = items.Count(i => i.DueDate.HasValue && i.DueDate.Value.Date == todayUtc);
        var overdueDays = items
            .Where(i => i.IsOverdue && i.DueDate.HasValue)
            .Select(i => Math.Max(1, (todayUtc - i.DueDate!.Value.Date).Days))
            .ToList();

        return new ReviewerQueueSummaryDto
        {
            PendingCount = items.Count,
            DueTodayCount = dueTodayCount,
            OverdueCount = overdueDays.Count,
            OldestOverdueDays = overdueDays.Count > 0 ? overdueDays.Max() : 0,
            CompletedThisWeekCount = completedThisWeekCount
        };
    }

    private static IEnumerable<ReviewerQueueItemDto> ApplyFilters(
        IEnumerable<ReviewerQueueItemDto> items,
        ReviewerQueueQuery query,
        DateTime todayUtc)
    {
        var filtered = items;

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            filtered = filtered.Where(i =>
                i.ChecklistItemName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || i.FileName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || i.ClientOrganisationName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || i.CaseCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                || i.StageName.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        if (query.OverdueOnly)
        {
            filtered = filtered.Where(i => i.IsOverdue);
        }

        if (!string.IsNullOrWhiteSpace(query.DueDate))
        {
            var dueFilter = query.DueDate.Trim().ToLowerInvariant();
            filtered = dueFilter switch
            {
                "overdue" => filtered.Where(i => i.IsOverdue),
                "today" => filtered.Where(i => i.DueDate.HasValue && i.DueDate.Value.Date == todayUtc),
                "this_week" or "week" => filtered.Where(i =>
                    i.DueDate.HasValue
                    && i.DueDate.Value.Date >= todayUtc
                    && i.DueDate.Value.Date <= todayUtc.AddDays(7)),
                "upcoming" => filtered.Where(i => i.DueDate.HasValue && i.DueDate.Value.Date > todayUtc),
                _ when DateTime.TryParse(
                        query.DueDate.Trim(),
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out var exactDate) =>
                    filtered.Where(i => i.DueDate.HasValue && i.DueDate.Value.Date == exactDate.Date),
                _ => filtered
            };
        }

        return filtered;
    }

    private static string ResolveStageName(OnboardingCaseItem? item, string checklistItemName)
    {
        var tag = item?.ReviewerName?.Trim();
        if (!string.IsNullOrWhiteSpace(tag))
        {
            if (tag.Equals("Legal", StringComparison.OrdinalIgnoreCase))
            {
                return "Legal review";
            }

            if (tag.Equals("Finance", StringComparison.OrdinalIgnoreCase))
            {
                return "Finance review";
            }

            if (tag.Equals("Compliance", StringComparison.OrdinalIgnoreCase))
            {
                return "Compliance review";
            }
        }

        var docLower = checklistItemName.ToLowerInvariant();
        if (docLower.Contains("tax") || docLower.Contains("bank") || docLower.Contains("financial"))
        {
            return "Finance review";
        }

        if (docLower.Contains("agreement") || docLower.Contains("registration") || docLower.Contains("id") || docLower.Contains("incorporation"))
        {
            return "Legal review";
        }

        return "Document review";
    }

    private static string BuildFallbackFileName(string checklistItemName)
    {
        var cleaned = new string(checklistItemName
            .ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')
            .ToArray())
            .Trim('-');

        while (cleaned.Contains("--", StringComparison.Ordinal))
        {
            cleaned = cleaned.Replace("--", "-", StringComparison.Ordinal);
        }

        return string.IsNullOrWhiteSpace(cleaned) ? "document.pdf" : $"{cleaned}.pdf";
    }

    private static string BuildChecklistInstructions(
        string checklistItemName,
        string clientOrganisationName,
        string stageName)
    {
        return $"Verify that {checklistItemName} submitted by {clientOrganisationName} is complete, legible, current, and meets {stageName.ToLowerInvariant()} standards before approving or returning it for correction.";
    }
}
