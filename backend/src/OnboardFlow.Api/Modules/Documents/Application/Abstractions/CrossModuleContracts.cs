using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace OnboardFlow.Api.Modules.Documents.Application.Abstractions;

public interface ICaseAccess
{
    Task<bool> CaseExistsAsync(Guid caseId, CancellationToken ct = default);
    Task<bool> CanClientAccessCaseAsync(Guid userId, Guid caseId, CancellationToken ct = default);
    Task<bool> CanReviewerDownloadAsync(
        Guid userId, Guid caseId, Guid checklistItemId, Guid documentId, Guid versionId, int versionNumber,
        CancellationToken ct = default);
    Task<bool> ChecklistItemBelongsToCaseAsync(Guid caseId, Guid checklistItemId, CancellationToken ct = default);
    Task<string?> GetChecklistItemStatusAsync(Guid checklistItemId, CancellationToken ct = default);
    Task<int?> GetLastRejectedVersionAsync(
        Guid caseId, Guid checklistItemId, Guid documentId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<Guid, string>> GetUserNamesAsync(
        IEnumerable<Guid> userIds, CancellationToken ct = default);
}

public sealed record ChecklistItemInfo(
    Guid Id,
    string DocumentName,
    bool IsRequired,
    DateTime? DueDate,
    Guid? AssignedReviewerId);

public interface IChecklistItemReader
{
    Task<ChecklistItemInfo?> GetItemAsync(Guid itemId, CancellationToken ct = default);
}

public interface ICurrentUser
{
    Guid? UserId { get; }
    bool IsInRole(string role);
}

public interface IAuditWriter
{
    Task WriteAsync(Guid actorId, string action, string entityType, Guid entityId, CancellationToken ct = default);
}

public sealed record DocumentRoutingOutcome(
    bool Routed,
    string? ItemStatus,
    Guid? ApprovalStepId,
    string? Warning);

public interface IDocumentApprovalRouter
{
    Task<DocumentRoutingOutcome> RouteAfterUploadAsync(
        Guid caseId,
        Guid checklistItemId,
        Guid documentId,
        Guid documentVersionId,
        int versionNumber,
        string fileName,
        Guid actorId,
        CancellationToken ct = default);
}
