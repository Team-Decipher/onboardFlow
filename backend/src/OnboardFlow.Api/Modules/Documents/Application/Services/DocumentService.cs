using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Modules.Documents.Application.Abstractions;
using OnboardFlow.Api.Modules.Documents.Application.DTOs;
using OnboardFlow.Api.Modules.Documents.Application.Storage;
using OnboardFlow.Api.Modules.Documents.Application.Validation;
using OnboardFlow.Api.Modules.Documents.Domain;
using OnboardFlow.Api.Modules.Documents.Infrastructure;
using OnboardFlow.Api.Modules.Onboarding.Domain;

namespace OnboardFlow.Api.Modules.Documents.Application.Services;

/// <summary>
/// Application service for US-20 document upload and case document metadata listing.
/// </summary>
public sealed class DocumentService : IDocumentService
{
    private readonly DocumentsDbContext _db;
    private readonly IFileStorage _fileStorage;
    private readonly IFileValidator _fileValidator;
    private readonly ICaseAccess _caseAccess;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _auditWriter;
    private readonly ILogger<DocumentService> _logger;
    private readonly IDocumentApprovalRouter? _approvalRouter;

    public DocumentService(
        DocumentsDbContext db,
        IFileStorage fileStorage,
        IFileValidator fileValidator,
        ICaseAccess caseAccess,
        ICurrentUser currentUser,
        IAuditWriter auditWriter,
        ILogger<DocumentService> logger,
        IDocumentApprovalRouter? approvalRouter = null)
    {
        _db = db;
        _fileStorage = fileStorage;
        _fileValidator = fileValidator;
        _caseAccess = caseAccess;
        _currentUser = currentUser;
        _auditWriter = auditWriter;
        _logger = logger;
        _approvalRouter = approvalRouter;
    }

    public async Task<DocumentOperationResult<UploadDocumentResponseDto>> UploadAsync(
        UploadDocumentCommand command,
        CancellationToken ct = default)
    {
        var userId = _currentUser.UserId;
        if (userId is null || !_currentUser.IsInRole(AppRoles.Client))
        {
            return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                StatusCodes.Status403Forbidden,
                null,
                "Forbidden",
                "Only clients may upload documents.");
        }

        if (!await _caseAccess.CaseExistsAsync(command.CaseId, ct))
        {
            return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                StatusCodes.Status404NotFound,
                null,
                "Not Found",
                "Case or checklist item not found.");
        }

        if (!await _caseAccess.CanClientAccessCaseAsync(userId.Value, command.CaseId, ct))
        {
            return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                StatusCodes.Status403Forbidden,
                null,
                "Forbidden",
                "You do not have access to this case.");
        }

        if (!await _caseAccess.ChecklistItemBelongsToCaseAsync(command.CaseId, command.ChecklistItemId, ct))
        {
            return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                StatusCodes.Status404NotFound,
                null,
                "Not Found",
                "Case or checklist item not found.");
        }

        if (command.Content is null)
        {
            return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                StatusCodes.Status400BadRequest,
                "file_missing",
                "File Missing",
                "A file part named 'file' is required.");
        }

        if (command.Length <= 0)
        {
            return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                StatusCodes.Status400BadRequest,
                "file_empty",
                "File Empty",
                "The selected file is empty.");
        }

        var sanitizedName = FileNameSanitizer.Sanitize(command.OriginalFileName);
        var contentType = string.IsNullOrWhiteSpace(command.ContentType)
            ? "application/octet-stream"
            : command.ContentType.Trim();
        if (contentType.Length > 100)
        {
            contentType = contentType[..100];
        }

        var validation = _fileValidator.Validate(new FileUploadInfo(
            sanitizedName,
            contentType,
            command.Length,
            command.Content));

        if (!validation.IsValid)
        {
            return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                StatusCodes.Status400BadRequest,
                validation.ErrorCode ?? "file_rejected",
                "File Rejected",
                validation.ErrorMessage ?? "The uploaded file was rejected.");
        }

        var document = await _db.Documents
            .Include(d => d.Versions)
            .FirstOrDefaultAsync(
                d => d.CaseId == command.CaseId && d.ChecklistItemId == command.ChecklistItemId,
                ct);
        var currentVersion = document?.Versions.Max(v => (int?)v.VersionNumber) ?? 0;
        var itemStatus = await _caseAccess.GetChecklistItemStatusAsync(command.ChecklistItemId, ct);
        if (itemStatus is null)
        {
            return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                StatusCodes.Status404NotFound,
                null,
                "Not Found",
                "Case or checklist item not found.");
        }

        if (command.ExpectedVersion is int expectedVersion && (currentVersion == 0 || expectedVersion != currentVersion))
        {
            return UploadConflict();
        }

        var isReplacement = document is not null;
        if (document is not null)
        {
            if (!string.Equals(itemStatus, OnboardingItemStatuses.NeedsCorrection, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(itemStatus, "NeedsCorrection", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(itemStatus, OnboardingItemStatuses.Rejected, StringComparison.OrdinalIgnoreCase))
            {
                return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                    StatusCodes.Status409Conflict,
                    "document_not_replaceable",
                    "Document Cannot Be Replaced",
                    "A replacement can only be uploaded after the document is returned for correction or rejected.");
            }

            // A saved replacement can exist while reviewer routing is still pending.
            var rejectedVersion = await _caseAccess.GetLastRejectedVersionAsync(
                command.CaseId, command.ChecklistItemId, document.Id, ct);
            if (rejectedVersion is int lastRejected && currentVersion > lastRejected)
            {
                return UploadConflict();
            }
        }

        var documentId = document?.Id ?? Guid.NewGuid();
        var versionNumber = currentVersion + 1;
        var now = DateTime.UtcNow;
        var blobName = $"cases/{command.CaseId}/{documentId}/v{versionNumber}/{Guid.NewGuid():N}";

        string sha256;
        long bytesUploaded;
        using (var hashingStream = new HashingReadStream(command.Content))
        {
            await _fileStorage.UploadAsync(blobName, hashingStream, contentType, ct);
            sha256 = hashingStream.GetSha256Hex();
            bytesUploaded = hashingStream.BytesRead > 0 ? hashingStream.BytesRead : command.Length;
        }

        document ??= new Document
        {
            Id = documentId,
            CaseId = command.CaseId,
            ChecklistItemId = command.ChecklistItemId,
            CreatedBy = userId.Value,
            CreatedAt = now
        };

        var version = new DocumentVersion
        {
            Id = Guid.NewGuid(),
            DocumentId = documentId,
            VersionNumber = versionNumber,
            OriginalFileName = sanitizedName,
            BlobName = blobName,
            ContentType = contentType,
            SizeBytes = bytesUploaded,
            Sha256 = sha256,
            UploadedBy = userId.Value,
            UploadedAt = now
        };

        if (!isReplacement)
        {
            document.Versions.Add(version);
        }

        try
        {
            await PersistWithAuditAsync(document, version, isReplacement, userId.Value, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_document_versions_document_id_version_number" or "IX_documents_case_id_checklist_item_id"
            })
        {
            await CompensateDeleteBlobAsync(blobName);
            return UploadConflict();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist document metadata for DocumentId {DocumentId}. Compensating by deleting blob {BlobName}.", documentId, blobName);
            await CompensateDeleteBlobAsync(blobName);
            return DocumentOperationResult<UploadDocumentResponseDto>.Fail(
                StatusCodes.Status500InternalServerError,
                "upload_failed",
                "Upload Failed",
                "An unexpected error occurred while saving the document.");
        }

        DocumentRoutingOutcome? routingOutcome = null;
        if (_approvalRouter is not null)
        {
            try
            {
                routingOutcome = await _approvalRouter.RouteAfterUploadAsync(
                    command.CaseId,
                    command.ChecklistItemId,
                    documentId,
                    version.Id,
                    versionNumber,
                    sanitizedName,
                    userId.Value,
                    ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Document {DocumentId} uploaded for item {ChecklistItemId}, but automatic routing to reviewer failed.",
                    documentId,
                    command.ChecklistItemId);
                routingOutcome = new DocumentRoutingOutcome(
                    false,
                    null,
                    null,
                    "Document uploaded, but automatic routing to the assigned reviewer could not be completed.");
            }
        }

        return DocumentOperationResult<UploadDocumentResponseDto>.Ok(
            StatusCodes.Status201Created,
            new UploadDocumentResponseDto(
                documentId,
                versionNumber,
                sanitizedName,
                contentType,
                bytesUploaded,
                now,
                routingOutcome?.Routed ?? false,
                routingOutcome?.ItemStatus,
                routingOutcome?.ApprovalStepId,
                routingOutcome?.Warning));
    }

    public async Task<DocumentOperationResult<IReadOnlyList<CaseDocumentListItemDto>>> ListForCaseAsync(
        Guid caseId,
        CancellationToken ct = default)
    {
        var userId = _currentUser.UserId;
        if (userId is null)
        {
            return DocumentOperationResult<IReadOnlyList<CaseDocumentListItemDto>>.Fail(
                StatusCodes.Status401Unauthorized,
                null,
                "Unauthorized",
                "Authentication is required.");
        }

        if (!await _caseAccess.CaseExistsAsync(caseId, ct))
        {
            return DocumentOperationResult<IReadOnlyList<CaseDocumentListItemDto>>.Fail(
                StatusCodes.Status404NotFound,
                null,
                "Not Found",
                "Case not found.");
        }

        var isElevated = _currentUser.IsInRole(AppRoles.Administrator) ||
                         _currentUser.IsInRole(AppRoles.OnboardingManager);

        if (!isElevated)
        {
            if (!_currentUser.IsInRole(AppRoles.Client) ||
                !await _caseAccess.CanClientAccessCaseAsync(userId.Value, caseId, ct))
            {
                return DocumentOperationResult<IReadOnlyList<CaseDocumentListItemDto>>.Fail(
                    StatusCodes.Status403Forbidden,
                    null,
                    "Forbidden",
                    "You do not have access to this case.");
            }
        }

        var items = await _db.Documents
            .AsNoTracking()
            .Where(d => d.CaseId == caseId)
            .Select(d => d.Versions
                .OrderByDescending(v => v.VersionNumber)
                .Select(v => new CaseDocumentListItemDto(
                    d.Id,
                    d.ChecklistItemId,
                    v.VersionNumber,
                    v.OriginalFileName,
                    v.ContentType,
                    v.SizeBytes,
                    v.UploadedAt,
                    v.UploadedBy))
                .FirstOrDefault())
            .Where(x => x != null)
            .Cast<CaseDocumentListItemDto>()
            .ToListAsync(ct);

        return DocumentOperationResult<IReadOnlyList<CaseDocumentListItemDto>>.Ok(
            StatusCodes.Status200OK,
            items);
    }

    public async Task<DocumentOperationResult<IReadOnlyList<DocumentVersionHistoryItemDto>>> GetVersionHistoryAsync(
        Guid caseId,
        Guid documentId,
        CancellationToken ct = default)
    {
        if (_currentUser.UserId is not Guid userId)
        {
            return DocumentOperationResult<IReadOnlyList<DocumentVersionHistoryItemDto>>.Fail(
                StatusCodes.Status401Unauthorized,
                null,
                "Unauthorized",
                "Authentication is required.");
        }

        // Check authorization before checking case/document existence to prevent ID enumeration.
        var canAccessCase = _currentUser.IsInRole(AppRoles.Administrator) ||
                            _currentUser.IsInRole(AppRoles.OnboardingManager) ||
                            (_currentUser.IsInRole(AppRoles.Client) &&
                             await _caseAccess.CanClientAccessCaseAsync(userId, caseId, ct));

        if (!canAccessCase && !_currentUser.IsInRole(AppRoles.Reviewer))
        {
            return DocumentOperationResult<IReadOnlyList<DocumentVersionHistoryItemDto>>.Fail(
                StatusCodes.Status403Forbidden,
                null,
                "Forbidden",
                "You do not have access to this case.");
        }

        var rawVersions = await _db.DocumentVersions
            .AsNoTracking()
            .Where(v => v.DocumentId == documentId && v.Document!.CaseId == caseId)
            .OrderByDescending(v => v.VersionNumber)
            .Select(v => new
            {
                v.Id,
                v.Document!.ChecklistItemId,
                v.VersionNumber,
                v.OriginalFileName,
                v.ContentType,
                v.SizeBytes,
                v.UploadedAt,
                v.UploadedBy
            })
            .ToListAsync(ct);

        if (rawVersions.Count == 0)
        {
            return DocumentOperationResult<IReadOnlyList<DocumentVersionHistoryItemDto>>.Fail(
                StatusCodes.Status404NotFound,
                "document_not_found",
                "Not Found",
                "Document not found.");
        }

        // Capture the true latest version before any per-version reviewer filtering.
        var latestVersionNumber = rawVersions[0].VersionNumber;
        var visibleVersions = rawVersions;

        if (!canAccessCase)
        {
            var filtered = new List<int>();
            for (var i = 0; i < rawVersions.Count; i++)
            {
                var candidate = rawVersions[i];
                if (await _caseAccess.CanReviewerDownloadAsync(
                    userId, caseId, candidate.ChecklistItemId, documentId, candidate.Id, candidate.VersionNumber, ct))
                {
                    filtered.Add(i);
                }
            }

            if (filtered.Count == 0)
            {
                return DocumentOperationResult<IReadOnlyList<DocumentVersionHistoryItemDto>>.Fail(
                    StatusCodes.Status404NotFound,
                    "document_not_found",
                    "Not Found",
                    "Document not found.");
            }

            visibleVersions = filtered.Select(i => rawVersions[i]).ToList();
        }

        var userNames = await _caseAccess.GetUserNamesAsync(
            visibleVersions.Select(v => v.UploadedBy), ct);

        var history = visibleVersions
            .Select(v =>
            {
                var resolvedName = userNames.TryGetValue(v.UploadedBy, out var fullName) &&
                                   !string.IsNullOrWhiteSpace(fullName)
                    ? fullName
                    : "Unknown user";

                return new DocumentVersionHistoryItemDto(
                    v.Id,
                    v.VersionNumber,
                    v.OriginalFileName,
                    v.ContentType,
                    v.SizeBytes,
                    v.UploadedAt,
                    v.UploadedBy,
                    v.VersionNumber == latestVersionNumber,
                    resolvedName);
            })
            .ToList();

        return DocumentOperationResult<IReadOnlyList<DocumentVersionHistoryItemDto>>.Ok(
            StatusCodes.Status200OK,
            history);
    }

    public async Task<DocumentOperationResult<DocumentDownloadDto>> DownloadAsync(
        Guid caseId, Guid documentId, int? versionNumber, CancellationToken ct = default)
    {
        if (_currentUser.UserId is not Guid userId)
        {
            return DocumentOperationResult<DocumentDownloadDto>.Fail(
                StatusCodes.Status401Unauthorized, null, "Unauthorized", "Authentication is required.");
        }

        var canAccessCase = _currentUser.IsInRole(AppRoles.Administrator) ||
                            _currentUser.IsInRole(AppRoles.OnboardingManager) ||
                            (_currentUser.IsInRole(AppRoles.Client) &&
                             await _caseAccess.CanClientAccessCaseAsync(userId, caseId, ct));
        if (!canAccessCase && !_currentUser.IsInRole(AppRoles.Reviewer))
        {
            return DocumentOperationResult<DocumentDownloadDto>.Fail(
                StatusCodes.Status403Forbidden, null, "Forbidden", "You do not have access to this case.");
        }

        var versions = _db.DocumentVersions.AsNoTracking()
            .Where(v => v.DocumentId == documentId && v.Document!.CaseId == caseId &&
                (versionNumber == null || v.VersionNumber == versionNumber))
            .OrderByDescending(v => v.VersionNumber)
            .Select(v => new { v.Id, v.VersionNumber, v.Document!.ChecklistItemId, v.BlobName, v.OriginalFileName });

        var version = canAccessCase ? await versions.FirstOrDefaultAsync(ct) : null;
        if (!canAccessCase)
        {
            await foreach (var candidate in versions.AsAsyncEnumerable().WithCancellation(ct))
            {
                if (await _caseAccess.CanReviewerDownloadAsync(
                    userId, caseId, candidate.ChecklistItemId, documentId, candidate.Id, candidate.VersionNumber, ct))
                {
                    version = candidate;
                    break;
                }
            }
        }

        if (version is null)
        {
            return DownloadNotFound();
        }

        try
        {
            var stream = await _fileStorage.OpenReadAsync(version.BlobName, ct);
            return DocumentOperationResult<DocumentDownloadDto>.Ok(
                StatusCodes.Status200OK, new DocumentDownloadDto(stream, version.OriginalFileName));
        }
        catch (FileNotFoundException)
        {
            return DownloadNotFound();
        }
    }

    private static DocumentOperationResult<DocumentDownloadDto> DownloadNotFound() =>
        DocumentOperationResult<DocumentDownloadDto>.Fail(
            StatusCodes.Status404NotFound, "document_not_found", "Not Found", "The document version is unavailable.");

    private async Task PersistWithAuditAsync(
        Document document,
        DocumentVersion version,
        bool isReplacement,
        Guid actorId,
        CancellationToken ct)
    {
        if (_db.Database.IsRelational())
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            if (isReplacement)
            {
                _db.DocumentVersions.Add(version);
            }
            else
            {
                _db.Documents.Add(document);
            }
            await _db.SaveChangesAsync(ct);
            await _auditWriter.WriteAsync(
                actorId,
                isReplacement ? "DocumentVersionUploaded" : "DocumentUploaded",
                nameof(Document),
                document.Id,
                ct);
            await tx.CommitAsync(ct);
        }
        else
        {
            if (isReplacement)
            {
                _db.DocumentVersions.Add(version);
            }
            else
            {
                _db.Documents.Add(document);
            }

            try
            {
                await _db.SaveChangesAsync(ct);
                await _auditWriter.WriteAsync(
                    actorId,
                    isReplacement ? "DocumentVersionUploaded" : "DocumentUploaded",
                    nameof(Document),
                    document.Id,
                    ct);
            }
            catch
            {
                if (isReplacement)
                {
                    _db.DocumentVersions.Remove(version);
                }
                else
                {
                    _db.Documents.Remove(document);
                }

                await _db.SaveChangesAsync(CancellationToken.None);
                throw;
            }
        }
    }

    private static DocumentOperationResult<UploadDocumentResponseDto> UploadConflict() =>
        DocumentOperationResult<UploadDocumentResponseDto>.Fail(
            StatusCodes.Status409Conflict, "document_version_changed", "Document Changed",
            "Reload your documents to see the latest submission before uploading again.");

    private async Task CompensateDeleteBlobAsync(string blobName)
    {
        try
        {
            await _fileStorage.DeleteAsync(blobName, CancellationToken.None);
        }
        catch (Exception deleteEx)
        {
            _logger.LogError(deleteEx, "Compensation failed: could not delete orphaned blob {BlobName}.", blobName);
        }
    }
}
