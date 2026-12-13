using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Modules.Documents.Application.Abstractions;
using OnboardFlow.Api.Modules.Documents.Application.Services;
using OnboardFlow.Api.Modules.Documents.Application.Storage;
using OnboardFlow.Api.Modules.Documents.Application.Validation;
using OnboardFlow.Api.Modules.Documents.Infrastructure;
using OnboardFlow.Api.Modules.Onboarding.Domain;

namespace OnboardFlow.Api.Tests.Documents;

public class DocumentServiceTests
{
    private static DocumentsDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<DocumentsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new DocumentsDbContext(options);
    }

    private sealed class FakeFileStorage : IFileStorage
    {
        public Dictionary<string, byte[]> Blobs { get; } = new();
        public List<string> DeletedBlobs { get; } = new();
        public bool ThrowOnUpload { get; set; }

        public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken ct = default)
        {
            if (ThrowOnUpload)
            {
                throw new InvalidOperationException("Simulated blob upload failure.");
            }

            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, ct);
            Blobs[blobName] = ms.ToArray();
        }

        public Task DeleteAsync(string blobName, CancellationToken ct = default)
        {
            DeletedBlobs.Add(blobName);
            Blobs.Remove(blobName);
            return Task.CompletedTask;
        }

        public Task<Stream> OpenReadAsync(string blobName, CancellationToken ct = default) =>
            Blobs.TryGetValue(blobName, out var data)
                ? Task.FromResult<Stream>(new MemoryStream(data))
                : throw new FileNotFoundException();
    }

    private sealed class FakeCaseAccess : ICaseAccess
    {
        public int? AssignedVersion { get; set; }
        public bool Exists { get; set; } = true;
        public bool CanAccess { get; set; } = true;
        public bool ItemBelongs { get; set; } = true;
        public string? ItemStatus { get; set; } = "Missing";
        public Dictionary<Guid, string> UserNames { get; } = new();

        public Task<int?> GetLastRejectedVersionAsync(
            Guid caseId, Guid checklistItemId, Guid documentId, CancellationToken ct = default) =>
            Task.FromResult<int?>(null);

        public Task<bool> CaseExistsAsync(Guid caseId, CancellationToken ct = default) => Task.FromResult(Exists);
        public Task<bool> CanClientAccessCaseAsync(Guid userId, Guid caseId, CancellationToken ct = default) => Task.FromResult(CanAccess);
        public Task<bool> ChecklistItemBelongsToCaseAsync(Guid caseId, Guid checklistItemId, CancellationToken ct = default) => Task.FromResult(ItemBelongs);
        public Task<bool> CanReviewerDownloadAsync(
            Guid userId, Guid caseId, Guid checklistItemId, Guid documentId, Guid versionId, int versionNumber,
            CancellationToken ct = default) => Task.FromResult(versionNumber == AssignedVersion);
        public Task<string?> GetChecklistItemStatusAsync(Guid checklistItemId, CancellationToken ct = default) => Task.FromResult(ItemStatus);
        public Task<IReadOnlyDictionary<Guid, string>> GetUserNamesAsync(
            IEnumerable<Guid> userIds, CancellationToken ct = default)
        {
            IReadOnlyDictionary<Guid, string> result = userIds
                .Where(id => UserNames.ContainsKey(id))
                .Distinct()
                .ToDictionary(id => id, id => UserNames[id]);
            return Task.FromResult(result);
        }
    }

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public Guid? UserId { get; set; } = Guid.NewGuid();
        public string Role { get; set; } = AppRoles.Client;
        public bool IsInRole(string role) => string.Equals(Role, role, StringComparison.Ordinal);
    }

    private sealed class FakeAuditWriter : IAuditWriter
    {
        public List<(Guid ActorId, string Action, string EntityType, Guid EntityId)> Entries { get; } = new();
        public bool ThrowOnWrite { get; set; }

        public Task WriteAsync(Guid actorId, string action, string entityType, Guid entityId, CancellationToken ct = default)
        {
            if (ThrowOnWrite)
            {
                throw new InvalidOperationException("Simulated DB/audit failure.");
            }
            Entries.Add((actorId, action, entityType, entityId));
            return Task.CompletedTask;
        }
    }

    private sealed class RejectingValidator : IFileValidator
    {
        public FileValidationResult Validate(FileUploadInfo file) =>
            FileValidationResult.Fail("file_rejected", "Blocked by custom validator.");
    }

    private static DocumentService CreateService(
        DocumentsDbContext db,
        FakeFileStorage? storage = null,
        IFileValidator? validator = null,
        FakeCaseAccess? caseAccess = null,
        FakeCurrentUser? currentUser = null,
        FakeAuditWriter? auditWriter = null)
    {
        return new DocumentService(
            db,
            storage ?? new FakeFileStorage(),
            validator ?? new PassThroughFileValidator(),
            caseAccess ?? new FakeCaseAccess(),
            currentUser ?? new FakeCurrentUser(),
            auditWriter ?? new FakeAuditWriter(),
            NullLogger<DocumentService>.Instance);
    }

    [Fact]
    public async Task DownloadAsync_StreamsAssignedVersionAndEnforcesCaseAccess()
    {
        await using var db = CreateInMemoryDb();
        var access = new FakeCaseAccess { AssignedVersion = 1 };
        var user = new FakeCurrentUser();
        var storage = new FakeFileStorage();
        var service = CreateService(db, storage: storage, caseAccess: access, currentUser: user);
        var caseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using var original = new MemoryStream("original"u8.ToArray());
        var first = await service.UploadAsync(new(caseId, itemId, "original.pdf", "application/pdf", original.Length, original));
        Assert.True(first.IsSuccess);
        access.ItemStatus = OnboardingItemStatuses.NeedsCorrection;
        using var corrected = new MemoryStream("corrected"u8.ToArray());
        var second = await service.UploadAsync(new(caseId, itemId, "corrected.pdf", "application/pdf", corrected.Length, corrected));
        Assert.True(second.IsSuccess);
        var documentId = first.Value!.DocumentId;

        var latest = await service.DownloadAsync(caseId, documentId, null);
        Assert.Equal("corrected.pdf", latest.Value!.FileName);
        await latest.Value.Content.DisposeAsync();

        access.CanAccess = false;
        Assert.Equal(403, (await service.DownloadAsync(caseId, documentId, 1)).StatusCode);
        user.Role = AppRoles.Reviewer;
        Assert.Equal(404, (await service.DownloadAsync(caseId, documentId, 2)).StatusCode);
        Assert.Equal(404, (await service.DownloadAsync(Guid.NewGuid(), documentId, 1)).StatusCode);
        var download = await service.DownloadAsync(caseId, documentId, 1);
        Assert.Equal("original.pdf", download.Value!.FileName);
        using var reader = new StreamReader(download.Value.Content);
        Assert.Equal("original", await reader.ReadToEndAsync());

        var latestAssigned = await service.DownloadAsync(caseId, documentId, null);
        Assert.Equal("original.pdf", latestAssigned.Value!.FileName);
        await latestAssigned.Value.Content.DisposeAsync();

        access.AssignedVersion = null;
        Assert.Equal(404, (await service.DownloadAsync(caseId, documentId, null)).StatusCode);
        access.AssignedVersion = 1;

        storage.Blobs.Clear();
        Assert.Equal(404, (await service.DownloadAsync(caseId, documentId, 1)).StatusCode);
    }

    [Fact]
    public async Task UploadAsync_EmptyFile_Returns400FileEmpty()
    {
        await using var db = CreateInMemoryDb();
        var service = CreateService(db);
        using var stream = new MemoryStream();

        var result = await service.UploadAsync(new UploadDocumentCommand(
            Guid.NewGuid(), Guid.NewGuid(), "empty.pdf", "application/pdf", 0, stream));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("file_empty", result.ErrorCode);
    }

    [Fact]
    public async Task UploadAsync_MissingFile_Returns400FileMissing()
    {
        await using var db = CreateInMemoryDb();
        var service = CreateService(db);

        var result = await service.UploadAsync(new UploadDocumentCommand(
            Guid.NewGuid(), Guid.NewGuid(), null, null, 0, null));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("file_missing", result.ErrorCode);
    }

    [Fact]
    public async Task UploadAsync_CallsFileValidator_AndReturns400WhenRejected()
    {
        await using var db = CreateInMemoryDb();
        var service = CreateService(db, validator: new RejectingValidator());
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("hello"));

        var result = await service.UploadAsync(new UploadDocumentCommand(
            Guid.NewGuid(), Guid.NewGuid(), "doc.pdf", "application/pdf", 5, stream));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal("file_rejected", result.ErrorCode);
        Assert.Equal("Blocked by custom validator.", result.ErrorDetail);
    }

    [Fact]
    public async Task UploadAsync_ClientOfAnotherCase_Returns403()
    {
        await using var db = CreateInMemoryDb();
        var service = CreateService(db, caseAccess: new FakeCaseAccess { Exists = true, CanAccess = false });
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("hello"));

        var result = await service.UploadAsync(new UploadDocumentCommand(
            Guid.NewGuid(), Guid.NewGuid(), "doc.pdf", "application/pdf", 5, stream));

        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
    }

    [Fact]
    public async Task UploadAsync_DuplicateItemOutsideCorrection_Returns409()
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage();
        var service = CreateService(db, storage: storage);
        var caseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using var s1 = new MemoryStream(Encoding.UTF8.GetBytes("first"));
        var first = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "first.pdf", "application/pdf", 5, s1));
        Assert.True(first.IsSuccess);

        using var s2 = new MemoryStream(Encoding.UTF8.GetBytes("second"));
        var second = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "second.pdf", "application/pdf", 6, s2));

        Assert.False(second.IsSuccess);
        Assert.Equal(409, second.StatusCode);
        Assert.Equal("document_not_replaceable", second.ErrorCode);
        Assert.Single(storage.Blobs);
    }

    [Fact]
    public async Task UploadAsync_NeedsCorrection_AppendsVersionAndPreservesOriginalBlob()
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage();
        var audit = new FakeAuditWriter();
        var caseAccess = new FakeCaseAccess();
        var service = CreateService(db, storage: storage, caseAccess: caseAccess, auditWriter: audit);
        var caseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using var firstStream = new MemoryStream(Encoding.UTF8.GetBytes("original"));
        var first = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "original.pdf", "application/pdf", 8, firstStream));
        Assert.True(first.IsSuccess);

        var originalVersion = await db.DocumentVersions.SingleAsync();
        var originalBlob = storage.Blobs[originalVersion.BlobName];
        caseAccess.ItemStatus = OnboardingItemStatuses.NeedsCorrection;

        using var correctedStream = new MemoryStream(Encoding.UTF8.GetBytes("corrected"));
        var corrected = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "corrected.pdf", "application/pdf", 9, correctedStream));

        Assert.True(corrected.IsSuccess);
        Assert.Equal(first.Value!.DocumentId, corrected.Value!.DocumentId);
        Assert.Equal(2, corrected.Value.VersionNumber);
        Assert.False(corrected.Value.Routed);
        Assert.Equal(2, await db.DocumentVersions.CountAsync());
        Assert.Equal(originalBlob, storage.Blobs[originalVersion.BlobName]);
        Assert.Equal(2, storage.Blobs.Count);
        Assert.Equal("DocumentVersionUploaded", audit.Entries[1].Action);
    }

    [Fact]
    public async Task UploadAsync_StorageFailure_LeavesNoDatabaseRows()
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage { ThrowOnUpload = true };
        var service = CreateService(db, storage: storage);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("payload"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UploadAsync(new UploadDocumentCommand(
                Guid.NewGuid(), Guid.NewGuid(), "doc.pdf", "application/pdf", 7, stream)));

        Assert.Empty(db.Documents);
        Assert.Empty(db.DocumentVersions);
    }

    [Fact]
    public async Task UploadAsync_DbOrAuditFailure_DeletesUploadedBlob()
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage();
        var audit = new FakeAuditWriter { ThrowOnWrite = true };
        var service = CreateService(db, storage: storage, auditWriter: audit);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("payload"));

        var result = await service.UploadAsync(new UploadDocumentCommand(
            Guid.NewGuid(), Guid.NewGuid(), "doc.pdf", "application/pdf", 7, stream));

        Assert.False(result.IsSuccess);
        Assert.Equal(500, result.StatusCode);
        Assert.Empty(storage.Blobs);
        Assert.Single(storage.DeletedBlobs);
        Assert.Empty(db.Documents);
        Assert.Empty(db.DocumentVersions);
    }

    [Fact]
    public async Task UploadAsync_ValidFile_StoresMetadataAndSha256AndAudit_AndListsWithoutStorageUrl()
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage();
        var audit = new FakeAuditWriter();
        var user = new FakeCurrentUser();
        var service = CreateService(db, storage: storage, currentUser: user, auditWriter: audit);

        var payload = Encoding.UTF8.GetBytes("bank-statement-content");
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(payload));
        var caseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using var stream = new MemoryStream(payload);
        var upload = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "../../bank-statement.pdf", "application/pdf", payload.Length, stream));

        Assert.True(upload.IsSuccess);
        Assert.Equal(201, upload.StatusCode);
        Assert.Equal(1, upload.Value!.VersionNumber);
        Assert.Equal("bank-statement.pdf", upload.Value.FileName);
        Assert.Equal(payload.Length, upload.Value.SizeBytes);

        var version = await db.DocumentVersions.SingleAsync();
        Assert.Equal(expectedSha, version.Sha256);
        Assert.StartsWith($"cases/{caseId}/{upload.Value.DocumentId}/v1/", version.BlobName);
        Assert.DoesNotContain("bank-statement", version.BlobName);

        Assert.Single(audit.Entries);
        Assert.Equal("DocumentUploaded", audit.Entries[0].Action);

        var list = await service.ListForCaseAsync(caseId);
        Assert.True(list.IsSuccess);
        var item = Assert.Single(list.Value!);
        Assert.Equal(upload.Value.DocumentId, item.DocumentId);
        Assert.Equal("bank-statement.pdf", item.FileName);
    }

    [Theory]
    [InlineData("script.sh", "application/x-sh", "#!/bin/sh\necho hi")]
    [InlineData("malware.exe", "application/octet-stream", "MZ\x90\x00")]
    [InlineData("spoofed.pdf", "application/pdf", "not-actually-a-pdf")]
    [InlineData("wrong-mime.png", "image/jpeg", "\x89PNG\r\n\x1A\n")]
    public async Task UploadAsync_WithFileTypeValidator_RejectsInvalidTypeAndStoresNothing(
        string fileName,
        string contentType,
        string payloadText)
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage();
        var audit = new FakeAuditWriter();
        var service = CreateService(db, storage: storage, validator: new FileTypeValidator(), auditWriter: audit);

        var payload = Encoding.UTF8.GetBytes(payloadText);
        using var stream = new MemoryStream(payload);

        var result = await service.UploadAsync(new UploadDocumentCommand(
            Guid.NewGuid(), Guid.NewGuid(), fileName, contentType, payload.Length, stream));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal(FileTypeValidator.UnsupportedFileTypeErrorCode, result.ErrorCode);
        Assert.Contains(FileValidationPolicy.AllowedFormatsSummary, result.ErrorDetail);
        Assert.Empty(storage.Blobs);
        Assert.Empty(db.Documents);
        Assert.Empty(db.DocumentVersions);
        Assert.Empty(audit.Entries);
    }

    [Fact]
    public async Task UploadAsync_WithFileTypeValidator_ValidPdf_PersistsFullPayloadAndExactSha256()
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage();
        var audit = new FakeAuditWriter();
        var service = CreateService(db, storage: storage, validator: new FileTypeValidator(), auditWriter: audit);

        var payload = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n");
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(payload));

        using var stream = new MemoryStream(payload);
        var result = await service.UploadAsync(new UploadDocumentCommand(
            Guid.NewGuid(), Guid.NewGuid(), "BANK-STATEMENT.PDF", "application/pdf", payload.Length, stream));

        Assert.True(result.IsSuccess);
        Assert.Equal(201, result.StatusCode);
        Assert.Equal(payload.Length, result.Value!.SizeBytes);

        var version = await db.DocumentVersions.SingleAsync();
        Assert.Equal(expectedSha, version.Sha256);
        var storedBlob = Assert.Single(storage.Blobs).Value;
        Assert.Equal(payload, storedBlob);
        Assert.Single(audit.Entries);
    }

    [Fact]
    public async Task GetVersionHistoryAsync_ReturnsMultipleVersionsNewestFirstWithMetadataAndNoBlobLeak()
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage();
        var access = new FakeCaseAccess();
        var user = new FakeCurrentUser { Role = AppRoles.Client };
        var service = CreateService(db, storage: storage, caseAccess: access, currentUser: user);
        var caseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using var v1Stream = new MemoryStream(Encoding.UTF8.GetBytes("v1-body"));
        var v1 = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "statement-v1.pdf", "application/pdf", v1Stream.Length, v1Stream));
        Assert.True(v1.IsSuccess);

        access.ItemStatus = OnboardingItemStatuses.NeedsCorrection;
        using var v2Stream = new MemoryStream(Encoding.UTF8.GetBytes("v2-body-longer"));
        var v2 = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "statement-v2.pdf", "application/pdf", v2Stream.Length, v2Stream));
        Assert.True(v2.IsSuccess);

        access.UserNames[user.UserId!.Value] = "Ada Lovelace";

        var history = await service.GetVersionHistoryAsync(caseId, v1.Value!.DocumentId);

        Assert.True(history.IsSuccess);
        Assert.Equal(200, history.StatusCode);
        var items = history.Value!;
        Assert.Equal(2, items.Count);

        Assert.Equal(2, items[0].VersionNumber);
        Assert.True(items[0].IsCurrent);
        Assert.Equal("statement-v2.pdf", items[0].FileName);
        Assert.Equal("application/pdf", items[0].ContentType);
        Assert.Equal(v2Stream.Length, items[0].SizeBytes);
        Assert.Equal(user.UserId, items[0].UploadedBy);
        Assert.Equal("Ada Lovelace", items[0].UploadedByName);
        Assert.NotEqual(Guid.Empty, items[0].VersionId);

        Assert.Equal(1, items[1].VersionNumber);
        Assert.False(items[1].IsCurrent);
        Assert.Equal("statement-v1.pdf", items[1].FileName);
        Assert.Equal("application/pdf", items[1].ContentType);
        Assert.Equal(v1Stream.Length, items[1].SizeBytes);
        Assert.Equal(user.UserId, items[1].UploadedBy);
        Assert.Equal("Ada Lovelace", items[1].UploadedByName);
        Assert.NotEqual(Guid.Empty, items[1].VersionId);

        var dtoPropNames = items[0].GetType().GetProperties().Select(p => p.Name).ToList();
        Assert.DoesNotContain(dtoPropNames, name => name.Contains("Blob", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(dtoPropNames, name => name.Contains("Url", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(dtoPropNames, name => name.Contains("Container", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(AppRoles.Client)]
    [InlineData(AppRoles.Administrator)]
    [InlineData(AppRoles.OnboardingManager)]
    public async Task GetVersionHistoryAsync_AllowsOwningClientAndElevatedRoles(string role)
    {
        await using var db = CreateInMemoryDb();
        var access = new FakeCaseAccess { CanAccess = true };
        var user = new FakeCurrentUser { Role = AppRoles.Client };
        var service = CreateService(db, caseAccess: access, currentUser: user);
        var caseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("payload"));
        var upload = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "doc.pdf", "application/pdf", stream.Length, stream));
        Assert.True(upload.IsSuccess);

        user.Role = role;
        if (role != AppRoles.Client)
        {
            access.CanAccess = false;
        }

        var history = await service.GetVersionHistoryAsync(caseId, upload.Value!.DocumentId);

        Assert.True(history.IsSuccess);
        Assert.Equal(200, history.StatusCode);
        var entry = Assert.Single(history.Value!);
        Assert.True(entry.IsCurrent);
    }

    [Fact]
    public async Task GetVersionHistoryAsync_ClientOfAnotherCase_Returns403()
    {
        await using var db = CreateInMemoryDb();
        var access = new FakeCaseAccess { Exists = true, CanAccess = true };
        var user = new FakeCurrentUser { Role = AppRoles.Client };
        var service = CreateService(db, caseAccess: access, currentUser: user);
        var caseId = Guid.NewGuid();

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("payload"));
        var upload = await service.UploadAsync(new UploadDocumentCommand(
            caseId, Guid.NewGuid(), "doc.pdf", "application/pdf", stream.Length, stream));
        Assert.True(upload.IsSuccess);

        access.CanAccess = false;
        var result = await service.GetVersionHistoryAsync(caseId, upload.Value!.DocumentId);

        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
    }

    [Fact]
    public async Task GetVersionHistoryAsync_Unauthenticated_Returns401()
    {
        await using var db = CreateInMemoryDb();
        var user = new FakeCurrentUser { UserId = null };
        var service = CreateService(db, currentUser: user);

        var result = await service.GetVersionHistoryAsync(Guid.NewGuid(), Guid.NewGuid());

        Assert.False(result.IsSuccess);
        Assert.Equal(401, result.StatusCode);
    }

    [Fact]
    public async Task GetVersionHistoryAsync_MissingCaseOrDocumentOrCrossCase_Returns404()
    {
        await using var db = CreateInMemoryDb();
        var access = new FakeCaseAccess { Exists = true, CanAccess = true };
        var user = new FakeCurrentUser { Role = AppRoles.Client };
        var service = CreateService(db, caseAccess: access, currentUser: user);
        var caseId = Guid.NewGuid();

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("payload"));
        var upload = await service.UploadAsync(new UploadDocumentCommand(
            caseId, Guid.NewGuid(), "doc.pdf", "application/pdf", stream.Length, stream));
        Assert.True(upload.IsSuccess);

        var missingDoc = await service.GetVersionHistoryAsync(caseId, Guid.NewGuid());
        Assert.False(missingDoc.IsSuccess);
        Assert.Equal(404, missingDoc.StatusCode);
        Assert.Equal("document_not_found", missingDoc.ErrorCode);

        var crossCase = await service.GetVersionHistoryAsync(Guid.NewGuid(), upload.Value!.DocumentId);
        Assert.False(crossCase.IsSuccess);
        Assert.Equal(404, crossCase.StatusCode);
        Assert.Equal("document_not_found", crossCase.ErrorCode);

        user.Role = AppRoles.Administrator;
        var missingCase = await service.GetVersionHistoryAsync(Guid.NewGuid(), upload.Value.DocumentId);
        Assert.False(missingCase.IsSuccess);
        Assert.Equal(404, missingCase.StatusCode);
    }

    [Fact]
    public async Task GetVersionHistoryAsync_UnauthorizedClient_Returns403EvenWhenCaseMissing()
    {
        await using var db = CreateInMemoryDb();
        var access = new FakeCaseAccess { Exists = false, CanAccess = false };
        var user = new FakeCurrentUser { Role = AppRoles.Client };
        var service = CreateService(db, caseAccess: access, currentUser: user);

        var result = await service.GetVersionHistoryAsync(Guid.NewGuid(), Guid.NewGuid());

        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
    }

    [Fact]
    public async Task GetVersionHistoryAsync_ReviewerSeesOnlyAssignedVersionsAndAccurateIsCurrent()
    {
        await using var db = CreateInMemoryDb();
        var access = new FakeCaseAccess { AssignedVersion = 1 };
        var user = new FakeCurrentUser { Role = AppRoles.Client };
        var service = CreateService(db, caseAccess: access, currentUser: user);
        var caseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using var v1Stream = new MemoryStream(Encoding.UTF8.GetBytes("v1-body"));
        var v1 = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "statement.pdf", "application/pdf", v1Stream.Length, v1Stream));
        Assert.True(v1.IsSuccess);

        access.ItemStatus = OnboardingItemStatuses.NeedsCorrection;
        using var v2Stream = new MemoryStream(Encoding.UTF8.GetBytes("v2-body"));
        var v2 = await service.UploadAsync(new UploadDocumentCommand(
            caseId, itemId, "statement.pdf", "application/pdf", v2Stream.Length, v2Stream));
        Assert.True(v2.IsSuccess);

        user.Role = AppRoles.Reviewer;
        access.CanAccess = false;

        var history = await service.GetVersionHistoryAsync(caseId, v1.Value!.DocumentId);

        Assert.True(history.IsSuccess);
        var entry = Assert.Single(history.Value!);
        Assert.Equal(1, entry.VersionNumber);
        Assert.False(entry.IsCurrent);
        Assert.Equal("Unknown user", entry.UploadedByName);

        access.AssignedVersion = null;
        var denied = await service.GetVersionHistoryAsync(caseId, v1.Value.DocumentId);
        Assert.False(denied.IsSuccess);
        Assert.Equal(404, denied.StatusCode);
        Assert.Equal("document_not_found", denied.ErrorCode);
    }
}
