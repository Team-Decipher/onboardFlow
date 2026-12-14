using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Modules.Documents.Application;
using OnboardFlow.Api.Modules.Documents.Application.Abstractions;
using OnboardFlow.Api.Modules.Documents.Application.Services;
using OnboardFlow.Api.Modules.Documents.Application.Storage;
using OnboardFlow.Api.Modules.Documents.Application.Validation;
using OnboardFlow.Api.Modules.Documents.Infrastructure;

namespace OnboardFlow.Api.Tests.Documents;

public class FileSizeValidationTests
{
    private const long FifteenMbBytes = 15L * 1024 * 1024;

    private static readonly byte[] ValidPdfHeader = { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37 };

    [Theory]
    [InlineData(1)]
    [InlineData(1024)]
    [InlineData(FifteenMbBytes)]
    public void FileSizeValidator_AllowsFilesWithin15MbLimit(long fileSizeBytes)
    {
        var validator = new FileSizeValidator(Options.Create(new DocumentsOptions
        {
            MaxFileSizeBytes = FifteenMbBytes
        }));

        using var stream = new MemoryStream(ValidPdfHeader);
        var result = validator.Validate(new FileUploadInfo("statement.pdf", "application/pdf", fileSizeBytes, stream));

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorCode);
        Assert.Null(result.ErrorMessage);
    }

    [Theory]
    [InlineData(FifteenMbBytes + 1)]
    [InlineData(20L * 1024 * 1024)]
    public void FileSizeValidator_RejectsFilesExceeding15MbLimit_WithClearMessage(long fileSizeBytes)
    {
        var validator = new FileSizeValidator(Options.Create(new DocumentsOptions
        {
            MaxFileSizeBytes = FifteenMbBytes
        }));

        using var stream = new MemoryStream(ValidPdfHeader);
        var result = validator.Validate(new FileUploadInfo("oversized.pdf", "application/pdf", fileSizeBytes, stream));

        Assert.False(result.IsValid);
        Assert.Equal(FileSizeValidator.FileTooLargeErrorCode, result.ErrorCode);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("15 MB", result.ErrorMessage);
    }

    [Fact]
    public void FileSizeValidator_ReadsLimitFromConfiguration()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Documents:MaxFileSizeBytes"] = (2L * 1024 * 1024).ToString()
            })
            .Build();

        var services = new ServiceCollection();
        services.AddOptions<DocumentsOptions>()
            .Bind(config.GetSection(DocumentsOptions.SectionName));
        services.AddScoped<FileSizeValidator>();

        using var provider = services.BuildServiceProvider();
        var validator = provider.GetRequiredService<FileSizeValidator>();

        using var stream = new MemoryStream(ValidPdfHeader);
        var atLimit = validator.Validate(new FileUploadInfo("ok.pdf", "application/pdf", 2L * 1024 * 1024, stream));
        var overLimit = validator.Validate(new FileUploadInfo("too-big.pdf", "application/pdf", (2L * 1024 * 1024) + 1, stream));

        Assert.True(atLimit.IsValid);
        Assert.False(overLimit.IsValid);
        Assert.Equal(FileSizeValidator.FileTooLargeErrorCode, overLimit.ErrorCode);
        Assert.Contains("2 MB", overLimit.ErrorMessage);
    }

    [Fact]
    public void AppSettings_ConfiguresMaxFileSizeBytesAs15Mb()
    {
        var outputAppSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var sourceAppSettingsPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "OnboardFlow.Api", "appsettings.json"));
        var appSettingsPath = File.Exists(outputAppSettingsPath)
            ? outputAppSettingsPath
            : sourceAppSettingsPath;

        Assert.True(File.Exists(appSettingsPath), $"Expected appsettings.json at {appSettingsPath}");

        var config = new ConfigurationBuilder()
            .AddJsonFile(appSettingsPath, optional: false)
            .Build();

        var options = new DocumentsOptions();
        config.GetSection(DocumentsOptions.SectionName).Bind(options);

        Assert.Equal(FifteenMbBytes, options.MaxFileSizeBytes);
    }

    [Fact]
    public async Task UploadAsync_Within15MbLimit_PassesValidationAndStores()
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage();
        var audit = new FakeAuditWriter();
        var validator = new CompositeFileValidator(
            new FileSizeValidator(Options.Create(new DocumentsOptions { MaxFileSizeBytes = FifteenMbBytes })),
            new FileTypeValidator());

        var service = CreateService(db, storage, validator, audit);

        var payload = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n");
        using var stream = new MemoryStream(payload);

        var result = await service.UploadAsync(new UploadDocumentCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "valid.pdf",
            "application/pdf",
            payload.Length,
            stream));

        Assert.True(result.IsSuccess);
        Assert.Equal(201, result.StatusCode);
        Assert.Single(storage.Blobs);
        Assert.Single(db.Documents);
        Assert.Single(db.DocumentVersions);
        Assert.Single(audit.Entries);
    }

    [Fact]
    public async Task UploadAsync_Exceeding15MbLimit_RejectsAndStoresNothing()
    {
        await using var db = CreateInMemoryDb();
        var storage = new FakeFileStorage();
        var audit = new FakeAuditWriter();
        var validator = new CompositeFileValidator(
            new FileSizeValidator(Options.Create(new DocumentsOptions { MaxFileSizeBytes = FifteenMbBytes })),
            new FileTypeValidator());

        var service = CreateService(db, storage, validator, audit);

        using var stream = new MemoryStream(ValidPdfHeader);
        var result = await service.UploadAsync(new UploadDocumentCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "oversized.pdf",
            "application/pdf",
            FifteenMbBytes + 1,
            stream));

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal(FileSizeValidator.FileTooLargeErrorCode, result.ErrorCode);
        Assert.NotNull(result.ErrorDetail);
        Assert.Contains("15 MB", result.ErrorDetail);
        Assert.Empty(storage.Blobs);
        Assert.Empty(db.Documents);
        Assert.Empty(db.DocumentVersions);
        Assert.Empty(audit.Entries);
    }

    private static DocumentsDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<DocumentsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new DocumentsDbContext(options);
    }

    private static DocumentService CreateService(
        DocumentsDbContext db,
        FakeFileStorage storage,
        IFileValidator validator,
        FakeAuditWriter audit)
    {
        return new DocumentService(
            db,
            storage,
            validator,
            new FakeCaseAccess(),
            new FakeCurrentUser(),
            audit,
            NullLogger<DocumentService>.Instance);
    }

    private sealed class FakeFileStorage : IFileStorage
    {
        public Dictionary<string, byte[]> Blobs { get; } = new();

        public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, ct);
            Blobs[blobName] = ms.ToArray();
        }

        public Task DeleteAsync(string blobName, CancellationToken ct = default)
        {
            Blobs.Remove(blobName);
            return Task.CompletedTask;
        }

        public Task<Stream> OpenReadAsync(string blobName, CancellationToken ct = default) =>
            Task.FromResult<Stream>(new MemoryStream(Blobs[blobName]));
    }

    private sealed class FakeCaseAccess : ICaseAccess
    {
        public Task<int?> GetLastRejectedVersionAsync(
            Guid caseId, Guid checklistItemId, Guid documentId, CancellationToken ct = default) =>
            Task.FromResult<int?>(null);

        public Task<bool> CaseExistsAsync(Guid caseId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> CanClientAccessCaseAsync(Guid userId, Guid caseId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> ChecklistItemBelongsToCaseAsync(Guid caseId, Guid checklistItemId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> CanReviewerDownloadAsync(
            Guid userId, Guid caseId, Guid checklistItemId, Guid documentId, Guid versionId, int versionNumber,
            CancellationToken ct = default) => Task.FromResult(false);
        public Task<string?> GetChecklistItemStatusAsync(Guid checklistItemId, CancellationToken ct = default) => Task.FromResult<string?>("Missing");
        public Task<IReadOnlyDictionary<Guid, string>> GetUserNamesAsync(
            IEnumerable<Guid> userIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>());
    }

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public Guid? UserId => Guid.Parse("11111111-1111-1111-1111-111111111111");
        public bool IsInRole(string role) => string.Equals(role, AppRoles.Client, StringComparison.Ordinal);
    }

    private sealed class FakeAuditWriter : IAuditWriter
    {
        public List<(Guid ActorId, string Action, string EntityType, Guid EntityId)> Entries { get; } = new();

        public Task WriteAsync(Guid actorId, string action, string entityType, Guid entityId, CancellationToken ct = default)
        {
            Entries.Add((actorId, action, entityType, entityId));
            return Task.CompletedTask;
        }
    }
}
