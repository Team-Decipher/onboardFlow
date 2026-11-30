using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Modules.Documents.Contracts;
using DocumentEntity = OnboardFlow.Api.Modules.Documents.Domain.Document;

namespace OnboardFlow.Api.Modules.Documents.Infrastructure;

public sealed class DocumentReader : IDocumentReader
{
    private readonly DocumentsDbContext _db;

    public DocumentReader(DocumentsDbContext db)
    {
        _db = db;
    }

    public async Task<DocumentMetadataDto?> GetDocumentForItemAsync(
        Guid caseId,
        Guid checklistItemId,
        CancellationToken ct = default)
    {
        return await QueryLatestDocuments(
                _db.Documents.AsNoTracking().Where(d => d.CaseId == caseId && d.ChecklistItemId == checklistItemId))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<DocumentMetadataDto>> GetDocumentsForCaseAsync(
        Guid caseId,
        CancellationToken ct = default)
    {
        return await QueryLatestDocuments(_db.Documents.AsNoTracking().Where(d => d.CaseId == caseId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, DocumentMetadataDto>> GetDocumentsByIdsAsync(
        IEnumerable<Guid> documentIds,
        CancellationToken ct = default)
    {
        var ids = documentIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, DocumentMetadataDto>();
        }

        var items = await QueryLatestDocuments(_db.Documents.AsNoTracking().Where(d => ids.Contains(d.Id)))
            .ToListAsync(ct);

        return items.ToDictionary(x => x.DocumentId);
    }

    private static IQueryable<DocumentMetadataDto> QueryLatestDocuments(IQueryable<DocumentEntity> query)
    {
        return query
            .Select(d => d.Versions
                .OrderByDescending(v => v.VersionNumber)
                .Select(v => new DocumentMetadataDto(
                    d.Id,
                    d.CaseId,
                    d.ChecklistItemId,
                    v.VersionNumber,
                    v.OriginalFileName,
                    v.ContentType,
                    v.SizeBytes,
                    v.UploadedAt,
                    v.UploadedBy,
                    v.Id))
                .FirstOrDefault())
            .Where(x => x != null)
            .Cast<DocumentMetadataDto>();
    }

    public async Task<IReadOnlyDictionary<Guid, DocumentMetadataDto>> GetDocumentVersionsByIdsAsync(
        IEnumerable<Guid> versionIds,
        CancellationToken ct = default)
    {
        var ids = versionIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, DocumentMetadataDto>();
        }

        var items = await _db.DocumentVersions
            .AsNoTracking()
            .Where(v => ids.Contains(v.Id) && v.Document != null)
            .Select(v => new DocumentMetadataDto(
                v.Document!.Id,
                v.Document.CaseId,
                v.Document.ChecklistItemId,
                v.VersionNumber,
                v.OriginalFileName,
                v.ContentType,
                v.SizeBytes,
                v.UploadedAt,
                v.UploadedBy,
                v.Id))
            .ToListAsync(ct);

        return items
            .Where(x => x.CurrentVersionId.HasValue)
            .ToDictionary(x => x.CurrentVersionId!.Value);
    }
}
