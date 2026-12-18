using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Cases.DTOs;
using OnboardFlow.Api.Modules.Documents.Contracts;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.Onboarding.DTOs;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Application service implementing US-26 document-to-reviewer routing.
/// </summary>
public sealed class ApprovalRoutingService : IApprovalRoutingService
{
    private readonly AppDbContext _context;
    private readonly IDocumentReader? _documentReader;
    private readonly TimeProvider _timeProvider;

    public ApprovalRoutingService(
        AppDbContext context,
        IDocumentReader? documentReader = null,
        TimeProvider? timeProvider = null)
    {
        _context = context;
        _documentReader = documentReader;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RouteDocumentResult> RouteDocumentToReviewerAsync(
        RouteDocumentCommand command,
        CancellationToken ct = default)
    {
        await using var tx = _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(ct) : null;
        if (tx is not null)
            await _context.LockCaseAndItemAsync(command.CaseId, command.ChecklistItemId, ct);

        var item = await _context.OnboardingCaseItems
            .Include(i => i.OnboardingCase)
            .Include(i => i.AssignedReviewer)
            .FirstOrDefaultAsync(
                i => i.Id == command.ChecklistItemId && i.OnboardingCaseId == command.CaseId,
                ct);

        if (item is null)
        {
            return new RouteDocumentResult
            {
                Found = false,
                HasDocument = false,
                Routed = false,
                Warning = $"Checklist item '{command.ChecklistItemId}' on case '{command.CaseId}' was not found."
            };
        }

        var docId = command.DocumentId;
        var versionId = command.DocumentVersionId;
        var versionNumber = command.DocumentVersionNumber;
        var fileName = command.UploadedFileName;

        if (_documentReader is not null)
        {
            var docMeta = await _documentReader.GetDocumentForItemAsync(command.CaseId, command.ChecklistItemId, ct);
            // An upload callback can arrive after deletion or a subsequent re-upload.
            if (tx is not null && ((docId.HasValue && docId != docMeta?.DocumentId) ||
                (versionId.HasValue && versionId != docMeta?.CurrentVersionId)))
            {
                return new RouteDocumentResult
                {
                    Found = true, HasDocument = false, Routed = false, Status = item.Status,
                    Warning = "This submission is no longer current. Refresh the case before routing."
                };
            }
            if (docMeta is not null)
            {
                docId ??= docMeta.DocumentId;
                versionId ??= docMeta.CurrentVersionId;
                versionNumber ??= docMeta.CurrentVersionNumber;
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    fileName = docMeta.FileName;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = item.UploadedFileName;
        }

        var hasDocument = docId.HasValue || !string.IsNullOrWhiteSpace(fileName);
        if (!hasDocument)
        {
            return new RouteDocumentResult
            {
                Found = true,
                HasDocument = false,
                Routed = false,
                Status = item.Status,
                Warning = $"No document has been uploaded for '{item.DocumentName}'. Upload a document before routing for review."
            };
        }

        // Sync uploaded file name cleanly even if routing is blocked by missing/deactivated reviewer
        var fileNameSynced = false;
        if (!string.IsNullOrWhiteSpace(fileName) && !string.Equals(item.UploadedFileName, fileName, StringComparison.Ordinal))
        {
            item.UploadedFileName = fileName;
            item.UpdatedAtUtc = DateTime.UtcNow;
            fileNameSynced = true;
        }

        var resolvedVersionNumber = versionNumber ?? 1;

        SemaphoreSlim? inMemoryRoutingLock = null;
        if (!_context.Database.IsRelational())
        {
            inMemoryRoutingLock = ApprovalStepLocks.GetRoutingLock(item.Id, versionId, resolvedVersionNumber);
            await inMemoryRoutingLock.WaitAsync(ct);
        }

        try
        {
            // Version-level idempotency: if this exact document version was already routed (whether Step 1 is pending,
            // promoted to Step 2..N, or already decided), return its existing run's current step without creating a duplicate.
            var existingStep = await FindExistingStepForVersionAsync(item.Id, docId, versionId, resolvedVersionNumber, ct);
            if (existingStep is not null)
            {
                var statusUpdated = false;
                if (existingStep.Status == ApprovalStepStatus.Pending &&
                    !string.Equals(item.Status, OnboardingItemStatuses.InReview, StringComparison.OrdinalIgnoreCase))
                {
                    item.Status = OnboardingItemStatuses.InReview;
                    item.ReviewerName = existingStep.Reviewer?.FullName ?? item.ReviewerName;
                    item.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
                    statusUpdated = true;
                }

                if (fileNameSynced || statusUpdated)
                {
                    await _context.SaveChangesAsync(ct);
                    if (tx is not null) await tx.CommitAsync(ct);
                }

                return new RouteDocumentResult
                {
                    Found = true,
                    HasDocument = true,
                    Routed = true,
                    AlreadyRouted = true,
                    Status = item.Status,
                    ApprovalStep = MapToDto(existingStep, existingStep.Reviewer?.FullName),
                    Warning = null
                };
            }

            var configuredSteps = await ApprovalSequenceResolver.ResolveConfiguredSequenceAsync(
                _context, item, item.OnboardingCase, ct);
            var firstConfiguredStep = configuredSteps.Count > 0 ? configuredSteps[0] : null;

            User? reviewer;
            Guid? targetReviewerId;
            if (firstConfiguredStep is not null)
            {
                targetReviewerId = firstConfiguredStep.ReviewerId;
                reviewer = firstConfiguredStep.Reviewer
                    ?? await _context.Users.FirstOrDefaultAsync(u => u.Id == firstConfiguredStep.ReviewerId, ct);
            }
            else
            {
                targetReviewerId = item.AssignedReviewerId;
                reviewer = item.AssignedReviewer;
            }

            if (!targetReviewerId.HasValue || reviewer is null || !reviewer.IsActive)
            {
                var statusUpdated = false;
                if (versionNumber is > 1 &&
                    (item.Status.Equals(OnboardingItemStatuses.Rejected, StringComparison.OrdinalIgnoreCase) ||
                     item.Status.Equals(OnboardingItemStatuses.NeedsCorrection, StringComparison.OrdinalIgnoreCase) ||
                     item.Status.Equals("NeedsCorrection", StringComparison.OrdinalIgnoreCase)) &&
                    !await _context.ApprovalSteps.AnyAsync(step =>
                        step.CaseChecklistItemId == item.Id &&
                        step.Status == ApprovalStepStatus.Rejected &&
                        step.DocumentVersionNumber >= versionNumber.Value, ct))
                {
                    item.Status = OnboardingItemStatuses.Submitted;
                    item.UpdatedAtUtc = DateTime.UtcNow;
                    statusUpdated = true;
                }

                if (fileNameSynced || statusUpdated)
                {
                    await _context.SaveChangesAsync(ct);
                    if (tx is not null) await tx.CommitAsync(ct);
                }

                return new RouteDocumentResult
                {
                    Found = true,
                    HasDocument = true,
                    Routed = false,
                    Status = item.Status,
                    Warning = targetReviewerId.HasValue && reviewer is not null
                        ? $"Assigned reviewer '{reviewer.FullName}' for '{item.DocumentName}' is deactivated. Assign an active reviewer to route this document for review."
                        : $"No reviewer is assigned to '{item.DocumentName}'. Assign a reviewer to route this document for review."
                };
            }

            var (actorName, actorEmail, actorRole) = await ResolveActorInfoAsync(command, ct);
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var totalSteps = configuredSteps.Count > 0 ? configuredSteps.Count : 1;
            var stepName = firstConfiguredStep?.StepName ?? string.Empty;
            var stepDueDate = firstConfiguredStep is not null && firstConfiguredStep.DueInDays > 0
                ? now.AddDays(firstConfiguredStep.DueInDays)
                : item.DueDate;

            // Pin an immutable workflow run snapshot to this routed document version so template edits mid-review
            // cannot alter remaining stages or queue hints for this document version.
            var workflowRun = new ApprovalWorkflowRun
            {
                Id = Guid.NewGuid(),
                CaseChecklistItemId = item.Id,
                OnboardingCaseId = item.OnboardingCaseId,
                DocumentId = docId,
                DocumentVersionId = versionId,
                DocumentVersionNumber = resolvedVersionNumber,
                TotalSteps = totalSteps,
                CreatedAtUtc = now
            };

            if (configuredSteps.Count > 0)
            {
                foreach (var stage in configuredSteps.OrderBy(s => s.SequenceOrder))
                {
                    workflowRun.SnapshotSteps.Add(new ApprovalWorkflowRunStep
                    {
                        Id = Guid.NewGuid(),
                        ApprovalWorkflowRunId = workflowRun.Id,
                        SequenceOrder = stage.SequenceOrder,
                        StepName = stage.StepName,
                        ReviewerId = stage.ReviewerId,
                        DueInDays = stage.DueInDays > 0 ? stage.DueInDays : 2
                    });
                }
            }
            else
            {
                workflowRun.SnapshotSteps.Add(new ApprovalWorkflowRunStep
                {
                    Id = Guid.NewGuid(),
                    ApprovalWorkflowRunId = workflowRun.Id,
                    SequenceOrder = 1,
                    StepName = string.Empty,
                    ReviewerId = reviewer.Id,
                    DueInDays = 0
                });
            }

            var approvalStep = new ApprovalStep
            {
                Id = Guid.NewGuid(),
                CaseChecklistItemId = item.Id,
                OnboardingCaseId = item.OnboardingCaseId,
                ApprovalWorkflowRunId = workflowRun.Id,
                DocumentId = docId,
                DocumentVersionId = versionId,
                DocumentVersionNumber = resolvedVersionNumber,
                ReviewerId = reviewer.Id,
                SequenceOrder = 1,
                TotalSteps = totalSteps,
                StepName = stepName,
                Status = ApprovalStepStatus.Pending,
                DueDate = stepDueDate,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            var caseRef = item.OnboardingCase?.ReferenceCode ?? item.OnboardingCaseId.ToString();
            var dueDateText = stepDueDate.HasValue
                ? stepDueDate.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
                : "No due date";
            var stepLabel = string.IsNullOrWhiteSpace(stepName)
                ? $"Step 1 of {totalSteps}"
                : $"{stepName} (Step 1 of {totalSteps})";

            var auditEntry = new AuditEntry
            {
                Id = Guid.NewGuid(),
                Action = "Document routed to reviewer",
                ActorId = command.ActorId?.ToString(),
                ActorName = actorName,
                ActorEmail = actorEmail,
                ActorRole = actorRole,
                RelatedCaseId = item.OnboardingCaseId,
                TargetEntity = nameof(ApprovalStep),
                TargetId = approvalStep.Id.ToString(),
                TimestampUtc = now,
                Details = $"Routed '{item.DocumentName}' (v{resolvedVersionNumber}) for case {caseRef} — {stepLabel} to reviewer '{reviewer.FullName}' (due: {dueDateText})."
            };

            if (tx is not null)
            {
                try
                {
                    await PersistRoutingTransactionAsync(item, reviewer.FullName, workflowRun, approvalStep, auditEntry, now, ct);
                    await tx.CommitAsync(ct);
                }
                catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
                {
                    await tx.RollbackAsync(ct);
                    _context.ChangeTracker.Clear();

                    var winningStep = await FindExistingStepForVersionAsync(item.Id, docId, versionId, resolvedVersionNumber, ct);
                    if (winningStep is null)
                    {
                        throw;
                    }

                    var currentItemStatus = await _context.OnboardingCaseItems
                        .AsNoTracking()
                        .Where(i => i.Id == item.Id)
                        .Select(i => i.Status)
                        .FirstOrDefaultAsync(ct) ?? OnboardingItemStatuses.InReview;

                    return new RouteDocumentResult
                    {
                        Found = true,
                        HasDocument = true,
                        Routed = true,
                        AlreadyRouted = true,
                        Status = currentItemStatus,
                        ApprovalStep = MapToDto(winningStep, winningStep.Reviewer?.FullName),
                        Warning = null
                    };
                }
            }
            else
            {
                await PersistRoutingTransactionAsync(item, reviewer.FullName, workflowRun, approvalStep, auditEntry, now, ct);
            }

            return new RouteDocumentResult
            {
                Found = true,
                HasDocument = true,
                Routed = true,
                AlreadyRouted = false,
                Status = item.Status,
                ApprovalStep = MapToDto(approvalStep, reviewer.FullName),
                Warning = null
            };
        }
        finally
        {
            inMemoryRoutingLock?.Release();
        }
    }

    private async Task<ApprovalStep?> FindExistingStepForVersionAsync(
        Guid caseChecklistItemId,
        Guid? docId,
        Guid? versionId,
        int resolvedVersionNumber,
        CancellationToken ct)
    {
        IQueryable<ApprovalStep> query = _context.ApprovalSteps
            .Include(s => s.Reviewer)
            .Where(s => s.CaseChecklistItemId == caseChecklistItemId);

        if (versionId.HasValue)
        {
            query = query.Where(s => s.DocumentVersionId == versionId.Value);
        }
        else if (docId.HasValue)
        {
            query = query.Where(s =>
                s.DocumentVersionNumber == resolvedVersionNumber &&
                (s.DocumentId == docId.Value || s.DocumentId == null));
        }
        else
        {
            query = query.Where(s => s.DocumentVersionNumber == resolvedVersionNumber);
        }

        var versionSteps = await query.ToListAsync(ct);
        if (versionSteps.Count == 0)
        {
            return null;
        }

        return versionSteps
            .Where(s => s.Status == ApprovalStepStatus.Pending)
            .OrderBy(s => s.SequenceOrder)
            .FirstOrDefault()
            ?? versionSteps
                .OrderByDescending(s => s.SequenceOrder)
                .ThenByDescending(s => s.CreatedAtUtc)
                .First();
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private async Task PersistRoutingTransactionAsync(
        OnboardingCaseItem item,
        string reviewerFullName,
        ApprovalWorkflowRun workflowRun,
        ApprovalStep approvalStep,
        AuditEntry auditEntry,
        DateTime now,
        CancellationToken ct)
    {
        item.Status = OnboardingItemStatuses.InReview;
        item.ReviewerName = reviewerFullName;
        item.UpdatedAtUtc = now;

        _context.ApprovalWorkflowRuns.Add(workflowRun);
        _context.ApprovalSteps.Add(approvalStep);
        _context.AuditLogs.Add(auditEntry);
        await _context.SaveChangesAsync(ct);
    }

    private async Task<(string ActorName, string? ActorEmail, string? ActorRole)> ResolveActorInfoAsync(
        RouteDocumentCommand command,
        CancellationToken ct)
    {
        var name = command.ActorName;
        var email = command.ActorEmail;
        var role = command.ActorRole;

        if (command.ActorId.HasValue && (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(email)))
        {
            var actorUser = await _context.Users
                .AsNoTracking()
                .Where(u => u.Id == command.ActorId.Value)
                .Select(u => new { u.FullName, u.Email, u.Role })
                .FirstOrDefaultAsync(ct);

            if (actorUser is not null)
            {
                name ??= actorUser.FullName;
                email ??= actorUser.Email;
                role ??= actorUser.Role;
            }
        }

        name ??= email ?? "System";
        return (name, email, role);
    }

    public async Task EnrichCaseDetailAsync(
        OnboardingCase domainCase,
        OnboardingCaseDetailDto detailDto,
        CancellationToken ct = default)
    {
        var domainItemsById = domainCase.Items.ToDictionary(i => i.Id);

        var caseSteps = await _context.ApprovalSteps
            .Include(s => s.Reviewer)
            .AsNoTracking()
            .Where(s => s.OnboardingCaseId == domainCase.Id)
            .OrderBy(s => s.Status == ApprovalStepStatus.Pending ? 0 : 1)
            .ThenByDescending(s => s.DocumentVersionNumber)
            .ThenByDescending(s => s.SequenceOrder)
            .ThenByDescending(s => s.CreatedAtUtc)
            .ToListAsync(ct);

        var stepsByItemId = caseSteps
            .GroupBy(s => s.CaseChecklistItemId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var docsByItemId = new Dictionary<Guid, DocumentMetadataDto>();
        if (_documentReader is not null)
        {
            var caseDocs = await _documentReader.GetDocumentsForCaseAsync(domainCase.Id, ct);
            foreach (var doc in caseDocs)
            {
                docsByItemId[doc.ChecklistItemId] = doc;
            }
        }

        foreach (var itemDto in detailDto.Items)
        {
            domainItemsById.TryGetValue(itemDto.Id, out var domainItem);
            docsByItemId.TryGetValue(itemDto.Id, out var docMeta);
            stepsByItemId.TryGetValue(itemDto.Id, out var itemSteps);
            if (docMeta is not null)
                itemSteps = itemSteps?.Where(s => s.DocumentId == null || s.DocumentId == docMeta.DocumentId).ToList();
            else if (itemDto.Status == OnboardingItemStatuses.NotUploaded)
                itemSteps = null;

            var activeStep = itemSteps?.FirstOrDefault(s =>
                (s.Status == ApprovalStepStatus.Pending || s.Status == ApprovalStepStatus.Approved) &&
                (docMeta is null || (s.DocumentVersionId is Guid stepVersionId
                    ? stepVersionId == docMeta.CurrentVersionId
                    : s.DocumentVersionNumber == docMeta.CurrentVersionNumber)));

            var latestStep = activeStep ?? itemSteps?.FirstOrDefault();
            var latestRejectedStep = itemSteps?.FirstOrDefault(s => s.Status == ApprovalStepStatus.Rejected);

            if (docMeta is not null)
            {
                itemDto.UploadedFileName = docMeta.FileName;
            }

            var isUploaded = docMeta is not null || !string.IsNullOrWhiteSpace(itemDto.UploadedFileName);
            var assignedReviewer = domainItem?.AssignedReviewer;
            var hasValidReviewer = domainItem is not null
                ? (domainItem.AssignedReviewerId.HasValue && assignedReviewer is not null && assignedReviewer.IsActive)
                : itemDto.AssignedReviewerId.HasValue;

            var isInReviewOrApproved =
                itemDto.Status.Equals(OnboardingItemStatuses.InReview, StringComparison.OrdinalIgnoreCase) ||
                itemDto.Status.Equals("InReview", StringComparison.OrdinalIgnoreCase) ||
                itemDto.Status.Equals(OnboardingItemStatuses.Approved, StringComparison.OrdinalIgnoreCase);

            var isNeedsCorrection =
                itemDto.Status.Equals(OnboardingItemStatuses.NeedsCorrection, StringComparison.OrdinalIgnoreCase) ||
                itemDto.Status.Equals("NeedsCorrection", StringComparison.OrdinalIgnoreCase);

            var isRejected =
                itemDto.Status.Equals(OnboardingItemStatuses.Rejected, StringComparison.OrdinalIgnoreCase);

            var awaitingRouting = (isRejected || isNeedsCorrection) &&
                docMeta is not null && latestRejectedStep is not null &&
                docMeta.CurrentVersionNumber > latestRejectedStep.DocumentVersionNumber &&
                activeStep is null;
            var isRouted = !awaitingRouting && (activeStep is not null || isInReviewOrApproved || isRejected || isNeedsCorrection);
            if (awaitingRouting)
            {
                itemDto.Status = OnboardingItemStatuses.Submitted;
            }
            var isUnrouted = isUploaded && !isRouted;

            string? routingWarning = null;
            if (isUnrouted)
            {
                if (!itemDto.AssignedReviewerId.HasValue || (domainItem is not null && assignedReviewer is null))
                {
                    routingWarning = $"No reviewer is assigned to '{itemDto.DocumentName}'. Assign a reviewer to route this document for review.";
                }
                else if (assignedReviewer is not null && !assignedReviewer.IsActive)
                {
                    routingWarning = $"Assigned reviewer '{assignedReviewer.FullName}' for '{itemDto.DocumentName}' is deactivated. Assign an active reviewer to route this document for review.";
                }
            }

            if (assignedReviewer is not null)
            {
                itemDto.ReviewerName = assignedReviewer.IsActive
                    ? assignedReviewer.FullName
                    : $"{assignedReviewer.FullName} (Deactivated)";
            }
            else if (!itemDto.AssignedReviewerId.HasValue && isUnrouted)
            {
                itemDto.ReviewerName = "No reviewer assigned";
            }
            else if (domainItem is not null && string.IsNullOrWhiteSpace(domainItem.ReviewerName))
            {
                itemDto.ReviewerName = "No reviewer assigned";
            }

            itemDto.HasAssignedReviewer = hasValidReviewer;
            itemDto.DocumentId = docMeta?.DocumentId ?? latestStep?.DocumentId;
            itemDto.DocumentVersionId = docMeta?.CurrentVersionId ?? latestStep?.DocumentVersionId;
            itemDto.IsUploaded = isUploaded;
            itemDto.IsRouted = isRouted;
            itemDto.IsUnrouted = isUnrouted;
            itemDto.RoutingWarning = routingWarning;
            itemDto.RejectionComment = latestRejectedStep?.DecisionComment;
            itemDto.RejectionReviewerName = latestRejectedStep?.Reviewer?.FullName;
            itemDto.RejectionReviewedAtUtc = latestRejectedStep?.ReviewedAtUtc;
            itemDto.ReviewedAtUtc = latestStep?.ReviewedAtUtc;
            itemDto.CurrentApprovalStep = latestStep is not null ? MapToDto(latestStep, itemDto.ReviewerName) : null;
        }

        detailDto.RoutingWarnings = detailDto.Items
            .Where(x => !string.IsNullOrWhiteSpace(x.RoutingWarning))
            .Select(x => x.RoutingWarning!)
            .ToList();
        detailDto.HasUnroutedDocuments = detailDto.Items.Any(x => x.IsUnrouted);
    }

    public static void PopulateSummaryWarnings(OnboardingCase onboardingCase, CaseSummaryDto dto)
    {
        if (onboardingCase.Items is null) return;

        var warnings = new List<string>();
        foreach (var item in onboardingCase.Items)
        {
            var isUploaded = !string.IsNullOrWhiteSpace(item.UploadedFileName);
            var isRoutedOrProcessed =
                string.Equals(item.Status, OnboardingItemStatuses.InReview, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.Status, "InReview", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.Status, OnboardingItemStatuses.Approved, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.Status, OnboardingItemStatuses.NeedsCorrection, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.Status, "NeedsCorrection", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.Status, OnboardingItemStatuses.Rejected, StringComparison.OrdinalIgnoreCase);

            if (isUploaded && !isRoutedOrProcessed)
            {
                if (!item.AssignedReviewerId.HasValue || item.AssignedReviewer is null)
                {
                    warnings.Add($"No reviewer is assigned to '{item.DocumentName}'. Assign a reviewer to route this document for review.");
                }
                else if (!item.AssignedReviewer.IsActive)
                {
                    warnings.Add($"Assigned reviewer '{item.AssignedReviewer.FullName}' for '{item.DocumentName}' is deactivated. Assign an active reviewer to route this document for review.");
                }
            }
        }

        dto.IsUnrouted = warnings.Count > 0;
        dto.RoutingWarnings = warnings;
    }

    public static ApprovalStepDto MapToDto(ApprovalStep step, string? reviewerName = null)
    {
        return new ApprovalStepDto
        {
            Id = step.Id,
            CaseChecklistItemId = step.CaseChecklistItemId,
            OnboardingCaseId = step.OnboardingCaseId,
            DocumentId = step.DocumentId,
            DocumentVersionId = step.DocumentVersionId,
            DocumentVersionNumber = step.DocumentVersionNumber,
            ReviewerId = step.ReviewerId,
            ReviewerName = reviewerName ?? step.Reviewer?.FullName ?? "Assigned Reviewer",
            SequenceOrder = step.SequenceOrder,
            TotalSteps = step.TotalSteps,
            StepName = step.StepName,
            Status = step.Status.ToString(),
            DecisionComment = step.DecisionComment,
            ReviewedAtUtc = step.ReviewedAtUtc,
            DueDate = step.DueDate,
            CreatedAtUtc = step.CreatedAtUtc,
            UpdatedAtUtc = step.UpdatedAtUtc
        };
    }
}
