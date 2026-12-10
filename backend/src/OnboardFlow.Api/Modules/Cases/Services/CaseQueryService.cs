using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Approvals.Services;
using OnboardFlow.Api.Modules.Cases.DTOs;
using OnboardFlow.Api.Modules.Cases.Repositories;
using OnboardFlow.Api.Modules.Documents.Contracts;
using OnboardFlow.Api.Modules.Onboarding.Domain;

namespace OnboardFlow.Api.Modules.Cases.Services;

public class CaseQueryService : ICaseQueryService
{
    private readonly ICaseRepository _repository;
    private readonly IDocumentReader? _documentReader;

    public CaseQueryService(ICaseRepository repository, IDocumentReader? documentReader = null)
    {
        _repository = repository;
        _documentReader = documentReader;
    }

    public async Task<IReadOnlyList<CaseSummaryDto>> SearchCasesAsync(string? search, string? stage, string? ownerId, string? status, string? clientType = null)
    {
        var cases = await _repository.GetCasesAsync();

        var query = cases.AsEnumerable();

        // 1. Search filter: Case-insensitive by Case ID (ReferenceCode) or Client Name
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c =>
                c.ReferenceCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (c.ClientOrganisation != null && c.ClientOrganisation.Name.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        // 2. Owner filter: By OwnerUserId Guid or Owner FullName
        if (!string.IsNullOrWhiteSpace(ownerId) && !string.Equals(ownerId, "all", StringComparison.OrdinalIgnoreCase) && !string.Equals(ownerId, "anyone", StringComparison.OrdinalIgnoreCase) && !string.Equals(ownerId, "all owners", StringComparison.OrdinalIgnoreCase))
        {
            if (Guid.TryParse(ownerId, out var parsedOwnerGuid))
            {
                query = query.Where(c => c.OwnerUserId == parsedOwnerGuid);
            }
            else
            {
                query = query.Where(c => c.OwnerUser != null && c.OwnerUser.FullName.Contains(ownerId.Trim(), StringComparison.OrdinalIgnoreCase));
            }
        }

        // 3. Client type filter: By ClientTypeId Guid or ClientType Name
        if (!string.IsNullOrWhiteSpace(clientType) &&
            !string.Equals(clientType, "all", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(clientType, "all types", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(clientType, "all client types", StringComparison.OrdinalIgnoreCase))
        {
            var trimmedType = clientType.Trim();
            if (Guid.TryParse(trimmedType, out var parsedTypeGuid))
            {
                query = query.Where(c => c.ClientTypeId == parsedTypeGuid);
            }
            else
            {
                query = query.Where(c => c.ClientType != null && string.Equals(c.ClientType.Name, trimmedType, StringComparison.OrdinalIgnoreCase));
            }
        }

        // Map domain cases to DTOs with computed Stage & normalized Status
        var dtoList = query.Select(MapToDto).ToList();

        // 4. Stage filter
        if (!string.IsNullOrWhiteSpace(stage) && !string.Equals(stage, "all", StringComparison.OrdinalIgnoreCase) && !string.Equals(stage, "all stages", StringComparison.OrdinalIgnoreCase))
        {
            dtoList = dtoList.Where(c => string.Equals(c.Stage, stage.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        }

        // 5. Status filter: "In progress" vs "Complete"
        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase) && !string.Equals(status, "all statuses", StringComparison.OrdinalIgnoreCase))
        {
            var trimmedStatus = status.Trim();
            if (string.Equals(trimmedStatus, "in progress", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmedStatus, "in_progress", StringComparison.OrdinalIgnoreCase))
            {
                dtoList = dtoList.Where(c => !string.Equals(c.Status, "Complete", StringComparison.OrdinalIgnoreCase) && !string.Equals(c.Status, "Completed", StringComparison.OrdinalIgnoreCase)).ToList();
            }
            else if (string.Equals(trimmedStatus, "complete", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(trimmedStatus, "completed", StringComparison.OrdinalIgnoreCase))
            {
                dtoList = dtoList.Where(c => string.Equals(c.Status, "Complete", StringComparison.OrdinalIgnoreCase) || string.Equals(c.Status, "Completed", StringComparison.OrdinalIgnoreCase)).ToList();
            }
            else
            {
                dtoList = dtoList.Where(c => string.Equals(c.Status, trimmedStatus, StringComparison.OrdinalIgnoreCase)).ToList();
            }
        }

        return dtoList;
    }

    public async Task<IReadOnlyList<CaseSummaryDto>> GetMyCasesAsync(Guid clientOrganisationId, string? search = null, string? status = null)
    {
        var cases = await _repository.GetCasesByClientOrganisationAsync(clientOrganisationId);
        var query = cases.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c =>
                c.ReferenceCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (c.ClientOrganisation != null && c.ClientOrganisation.Name.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        var dtoList = query.Select(MapToDto).ToList();

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
        {
            var trimmedStatus = status.Trim();
            dtoList = dtoList.Where(c => string.Equals(c.Status, trimmedStatus, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return dtoList;
    }

    public async Task<CaseDetailDto?> GetMyCaseDetailAsync(Guid clientOrganisationId)
    {
        var onboardingCase = await _repository.GetLatestCaseForClientOrganisationAsync(clientOrganisationId);
        if (onboardingCase == null)
            return null;

        return await MapToDetailDtoAsync(onboardingCase);
    }

    public async Task<CaseFilterOptionsDto> GetFilterOptionsAsync()
    {
        var owners = await _repository.GetCaseOwnersAsync();
        var clientTypes = await _repository.GetClientTypesAsync();

        return new CaseFilterOptionsDto
        {
            Stages = new List<string>
            {
                "Document collection",
                "Document review",
                "Sequential approval",
                "Completed"
            },
            Owners = owners.Select(u => new CaseOwnerOptionDto
            {
                Id = u.Id,
                FullName = u.FullName
            }).ToList(),
            ClientTypes = clientTypes.Select(t => new CaseClientTypeOptionDto
            {
                Id = t.Id,
                Name = t.Name
            }).ToList(),
            Statuses = new List<string>
            {
                "In progress",
                "Complete"
            }
        };
    }

    public async Task<CaseSummaryDto?> GetCaseSummaryByIdAsync(Guid id)
    {
        var onboardingCase = await _repository.GetCaseByIdAsync(id);
        return onboardingCase == null ? null : MapToDto(onboardingCase);
    }

    public async Task<CaseDetailDto?> GetCaseDetailByIdAsync(Guid id)
    {
        var onboardingCase = await _repository.GetCaseByIdAsync(id);
        if (onboardingCase == null)
            return null;

        return await MapToDetailDtoAsync(onboardingCase);
    }

    public async Task<CaseDetailDto?> GetCaseDetailByIdOrReferenceAsync(string idOrRef)
    {
        var onboardingCase = await _repository.GetCaseByIdOrReferenceAsync(idOrRef);
        if (onboardingCase == null)
            return null;

        return await MapToDetailDtoAsync(onboardingCase);
    }

    private async Task<CaseDetailDto> MapToDetailDtoAsync(OnboardingCase c)
    {
        var stage = DetermineStage(c);
        var normalizedStatus = DetermineStatus(c);

        var clientCode = !string.IsNullOrWhiteSpace(c.ClientOrganisation?.RegistrationNumber)
            ? c.ClientOrganisation.RegistrationNumber
            : $"CL-{Math.Abs(c.ClientOrganisationId.GetHashCode()) % 9000 + 1000}";

        var templateName = c.ClientType?.DefaultChecklistTemplate != null
            ? $"{c.ClientType.DefaultChecklistTemplate.Name} {c.ClientType.DefaultChecklistTemplate.Version}".Trim()
            : (c.ClientType != null ? $"{c.ClientType.Name} onboarding" : "Default checklist");

        var checklistItems = new List<CaseDetailChecklistItemDto>();

        if (c.Items != null && c.Items.Count > 0)
        {
            foreach (var item in c.Items.OrderBy(i => i.OrderIndex))
            {
                var dueDate = item.DueDate ?? c.TargetCompletionDate;
                var reviewerName = item.AssignedReviewer?.FullName ?? item.ReviewerName ?? "Unassigned";

                var mappedStatus = item.Status switch
                {
                    "Approved" => "Approved",
                    OnboardingItemStatuses.Submitted => OnboardingItemStatuses.Submitted,
                    "In review" or "InReview" or "Pending review" or "Pending" => "Pending review",
                    "Needs correction" or "NeedsCorrection" => "Needs correction",
                    "Rejected" => "Rejected",
                    _ => "Not submitted"
                };

                checklistItems.Add(new CaseDetailChecklistItemDto
                {
                    Id = item.Id,
                    DocumentName = item.DocumentName,
                    RequirementType = item.IsRequired ? "Required" : "Optional",
                    IsRequired = item.IsRequired,
                    AssignedReviewer = reviewerName,
                    AssignedReviewerId = item.AssignedReviewerId,
                    DueDate = dueDate,
                    DueDateDisplay = dueDate.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
                    Status = mappedStatus
                });
            }
        }

        var requiredApproved = checklistItems.Count(i => i.IsRequired && i.Status == "Approved");
        var requiredTotal = checklistItems.Count(i => i.IsRequired);
        var progressPct = requiredTotal > 0 ? (int)Math.Round((double)requiredApproved / requiredTotal * 100) : 0;

        // Fetch real approval steps (empty list if none exist)
        var dbSteps = await _repository.GetApprovalStepsForCaseAsync(c.Id);
        var latestStepByItemId = dbSteps
            .OrderByDescending(s => s.ReviewedAtUtc ?? s.UpdatedAtUtc ?? s.CreatedAtUtc)
            .GroupBy(s => s.CaseChecklistItemId)
            .ToDictionary(g => g.Key, g => g.First());

        var docVersionsByItemId = new Dictionary<Guid, int>();
        if (_documentReader is not null)
        {
            var caseDocs = await _documentReader.GetDocumentsForCaseAsync(c.Id);
            foreach (var doc in caseDocs)
            {
                if (doc.CurrentVersionNumber > 0)
                {
                    docVersionsByItemId[doc.ChecklistItemId] = doc.CurrentVersionNumber;
                }
            }
        }

        foreach (var item in checklistItems)
        {
            if (latestStepByItemId.TryGetValue(item.Id, out var latestStep))
            {
                if (!string.IsNullOrWhiteSpace(latestStep.DecisionComment))
                {
                    item.RejectionComment = latestStep.DecisionComment;
                }

                if (latestStep.DocumentVersionNumber > 0)
                {
                    item.CurrentVersionNumber = latestStep.DocumentVersionNumber;
                }
            }

            if (docVersionsByItemId.TryGetValue(item.Id, out var currentVersion))
            {
                item.CurrentVersionNumber = currentVersion;
            }
        }

        var approvalSteps = new List<CaseDetailApprovalStepDto>();

        if (dbSteps.Any())
        {
            foreach (var step in dbSteps.OrderBy(s => s.SequenceOrder))
            {
                var stepName = step.SequenceOrder switch
                {
                    1 => "Legal Review",
                    2 => "Finance Review",
                    3 => "Final Approval",
                    _ => $"Step {step.SequenceOrder}"
                };

                var stepStatus = step.Status switch
                {
                    Modules.Approvals.Domain.ApprovalStepStatus.Approved => "Approved",
                    Modules.Approvals.Domain.ApprovalStepStatus.Rejected => "Rejected",
                    Modules.Approvals.Domain.ApprovalStepStatus.Pending => "Pending review",
                    Modules.Approvals.Domain.ApprovalStepStatus.Skipped => "Skipped",
                    Modules.Approvals.Domain.ApprovalStepStatus.Reassigned => "Reassigned",
                    _ => "Awaiting prior step"
                };

                approvalSteps.Add(new CaseDetailApprovalStepDto
                {
                    Id = step.Id,
                    CaseChecklistItemId = step.CaseChecklistItemId,
                    DocumentName = step.CaseChecklistItem?.DocumentName,
                    Step = stepName,
                    Reviewer = step.Reviewer?.FullName ?? "Unassigned",
                    ReviewerId = step.ReviewerId,
                    DueDate = step.DueDate,
                    DueDateDisplay = step.DueDate?.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) ?? "—",
                    Status = stepStatus
                });
            }
        }

        // Fetch real audit log timeline events (empty list if none exist)
        var dbAudits = await _repository.GetAuditLogsForCaseAsync(c.Id, c.ReferenceCode);
        var timelineEvents = new List<CaseDetailTimelineEventDto>();

        if (dbAudits.Any())
        {
            foreach (var a in dbAudits.OrderByDescending(a => a.TimestampUtc))
            {
                timelineEvents.Add(new CaseDetailTimelineEventDto
                {
                    Id = a.Id,
                    DateDisplay = a.TimestampUtc.ToString("dd MMM · HH:mm · yyyy", System.Globalization.CultureInfo.InvariantCulture),
                    Title = a.Action.Replace("_", " ").ToLowerInvariant(),
                    Description = $"{a.ActorName ?? a.User ?? "System"} · {a.Details}",
                    Status = "Completed",
                    TimestampUtc = a.TimestampUtc
                });
            }
        }

        string? bannerMsg = null;
        string? bannerSub = null;
        var correctionItems = checklistItems
            .Where(i => i.IsRequired && i.Status == "Needs correction")
            .ToList();
        var rejectedItems = checklistItems.Where(i => i.IsRequired && i.Status == "Rejected").ToList();
        var overdueItems = checklistItems.Where(i =>
            i.IsRequired &&
            i.Status == "Pending review" &&
            i.DueDate.HasValue &&
            i.DueDate.Value.Date < DateTime.UtcNow.Date).ToList();

        if ((correctionItems.Any() || rejectedItems.Any()) && overdueItems.Any())
        {
            bannerMsg = "Blocked and overdue work";
            var blockedItem = correctionItems.FirstOrDefault() ?? rejectedItems[0];
            bannerSub = $"{blockedItem.DocumentName} needs a client correction. {overdueItems[0].DocumentName} review is overdue (due {overdueItems[0].DueDateDisplay}). Required documents must be approved for automatic completion; optional documents do not block completion.";
        }
        else if (correctionItems.Any())
        {
            bannerMsg = "Blocked work";
            bannerSub = $"{correctionItems[0].DocumentName} was returned for correction. Required documents must be approved for automatic completion.";
        }
        else if (rejectedItems.Any())
        {
            bannerMsg = "Blocked work";
            bannerSub = $"{rejectedItems[0].DocumentName} needs a client correction before onboarding can complete. Required documents must be approved for automatic completion.";
        }
        else if (overdueItems.Any())
        {
            bannerMsg = "Overdue work";
            bannerSub = $"{overdueItems[0].DocumentName} review is overdue (due {overdueItems[0].DueDateDisplay}). Required documents must be approved for automatic completion.";
        }

        return new CaseDetailDto
        {
            Id = c.Id,
            ClientOrganisationId = c.ClientOrganisationId,
            CaseReference = c.ReferenceCode,
            ClientCode = clientCode,
            ClientOrganisationName = c.ClientOrganisation?.Name ?? "Unknown Organisation",
            ClientTypeName = c.ClientType?.Name ?? "Standard",
            ChecklistTemplateName = templateName,
            CaseOwnerName = c.OwnerUser?.FullName ?? "Unassigned",
            CaseOwnerEmail = c.OwnerUser?.Email,
            StartDate = c.CreatedAtUtc,
            Stage = stage,
            Status = normalizedStatus,
            ProgressPercentage = progressPct,
            RequiredApprovedCount = requiredApproved,
            RequiredTotalCount = requiredTotal,
            AttentionBannerMessage = bannerMsg,
            AttentionBannerSubtitle = bannerSub,
            ChecklistItems = checklistItems,
            ApprovalSteps = approvalSteps,
            TimelineEvents = timelineEvents
        };
    }

    private static CaseSummaryDto MapToDto(OnboardingCase c)
    {
        var stage = DetermineStage(c);
        var normalizedStatus = DetermineStatus(c);

        var dto = new CaseSummaryDto
        {
            Id = c.Id,
            CaseReference = c.ReferenceCode,
            ClientOrganisationName = c.ClientOrganisation?.Name ?? "Unknown Organisation",
            CaseOwnerName = c.OwnerUser?.FullName ?? "Unassigned",
            StartDate = c.CreatedAtUtc,
            Stage = stage,
            Status = normalizedStatus,
            OwnerUserId = c.OwnerUserId,
            ClientOrganisationId = c.ClientOrganisationId,
            ClientTypeId = c.ClientTypeId,
            ClientTypeName = c.ClientType?.Name ?? "Standard"
        };

        ApprovalRoutingService.PopulateSummaryWarnings(c, dto);
        return dto;
    }

    private static string DetermineStage(OnboardingCase c)
    {
        if (string.Equals(c.Status, "Completed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Status, "Complete", StringComparison.OrdinalIgnoreCase))
        {
            return "Completed";
        }

        // If items are present, check item progression
        if (c.Items != null && c.Items.Count > 0)
        {
            var approvedCount = c.Items.Count(i => string.Equals(i.Status, "Approved", StringComparison.OrdinalIgnoreCase));
            var inReviewCount = c.Items.Count(i => string.Equals(i.Status, "In review", StringComparison.OrdinalIgnoreCase));
            var totalCount = c.Items.Count;

            if (approvedCount == totalCount)
            {
                return "Completed";
            }

            if (approvedCount >= totalCount / 2 && inReviewCount > 0)
            {
                return "Sequential approval";
            }

            if (inReviewCount > 0 || approvedCount > 0)
            {
                return "Document review";
            }
        }

        return "Document collection";
    }

    private static string DetermineStatus(OnboardingCase c)
    {
        if (string.Equals(c.Status, "Completed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Status, "Complete", StringComparison.OrdinalIgnoreCase))
        {
            return "Complete";
        }

        return "In progress";
    }
}
