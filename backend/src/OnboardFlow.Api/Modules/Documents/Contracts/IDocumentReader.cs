using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace OnboardFlow.Api.Modules.Documents.Contracts;

/// <summary>
/// Read-only document metadata exposed by the Documents module to other modules.
/// </summary>
public sealed record DocumentMetadataDto(
    Guid DocumentId,
    Guid CaseId,
    Guid ChecklistItemId,
    int CurrentVersionNumber,
    string FileName,
    string ContentType,
    long SizeBytes,
    DateTime UploadedAt,
    Guid UploadedBy,
    Guid? CurrentVersionId = null);

/// <summary>
/// Public contract for other modules to query document metadata without accessing file bytes or storage URLs.
/// </summary>
public interface IDocumentReader
{
    Task<DocumentMetadataDto?> GetDocumentForItemAsync(Guid caseId, Guid checklistItemId, CancellationToken ct = default);
    Task<IReadOnlyList<DocumentMetadataDto>> GetDocumentsForCaseAsync(Guid caseId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<Guid, DocumentMetadataDto>> GetDocumentsByIdsAsync(
        IEnumerable<Guid> documentIds,
        CancellationToken ct = default);
    Task<IReadOnlyDictionary<Guid, DocumentMetadataDto>> GetDocumentVersionsByIdsAsync(
        IEnumerable<Guid> versionIds,
        CancellationToken ct = default);
}
