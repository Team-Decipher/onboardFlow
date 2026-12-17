using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Documents.Application.Abstractions;
using OnboardFlow.Api.Modules.Documents.Application.Services;
using OnboardFlow.Api.Modules.Documents.Domain;
using OnboardFlow.Api.Modules.Documents.Infrastructure;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Tests.Documents;

public class DocumentDeletionTests
{
    private sealed record Actor(Guid? UserId, string Role) : ICurrentUser
    {
        public bool IsInRole(string role) => role == Role;
    }

    [Theory]
    [InlineData(AppRoles.Client, "reason", 403)]
    [InlineData(AppRoles.Reviewer, "reason", 403)]
    [InlineData(AppRoles.Administrator, null, 400)]
    [InlineData(AppRoles.OnboardingManager, "  \t ", 400)]
    public async Task RejectsInvalidRequestsBeforeDatabaseAccess(string role, string? reason, int expected)
    {
        var service = new DocumentDeletionService(null!, new Actor(Guid.NewGuid(), role), new DeleteDocumentValidator());
        var result = await service.DeleteAsync(Guid.NewGuid(), Guid.NewGuid(), new(reason), default);
        Assert.Equal(expected, result.StatusCode);
    }

    [Theory]
    [InlineData(AppRoles.Administrator)]
    [InlineData(AppRoles.OnboardingManager)]
    public async Task DeletesAndAuditsInPostgres(string role)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(connection)) return; // Supplied by Docker Compose.
        var testDb = new NpgsqlConnectionStringBuilder(connection)
        {
            Database = $"delete_test_{Guid.NewGuid():N}", Pooling = false
        };
        await using var app = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(testDb.ConnectionString).Options);
        await using var docs = new DocumentsDbContext(new DbContextOptionsBuilder<DocumentsDbContext>()
            .UseNpgsql(testDb.ConnectionString, o => o.MigrationsHistoryTable("__EFMigrationsHistory", "documents")).Options);
        try
        {
            await app.Database.MigrateAsync();
            await docs.Database.MigrateAsync();
            var owner = new User { Email = "actor@example.test", FullName = "Actor", Role = role };
            var item = new OnboardingCaseItem
            {
                DocumentName = "Proof", UploadedFileName = "proof.pdf", Status = "Approved",
                OnboardingCase = new OnboardingCase
                {
                    ReferenceCode = "TEST", OwnerUser = owner, TargetCompletionDate = DateTime.UtcNow,
                    ClientOrganisation = new ClientOrganisation { Name = "Test" },
                    ClientType = new Api.Models.ClientType { Name = "Test" }
                }
            };
            app.OnboardingCaseItems.Add(item);
            await app.SaveChangesAsync();
            var doc = new Document { CaseId = item.OnboardingCaseId, ChecklistItemId = item.Id, CreatedBy = owner.Id };
            doc.Versions.Add(new DocumentVersion { VersionNumber = 1, OriginalFileName = "proof.pdf", UploadedBy = owner.Id });
            docs.Documents.Add(doc);
            await docs.SaveChangesAsync();
            docs.ChangeTracker.Clear();
            app.ChangeTracker.Clear();

            var actor = new Actor(owner.Id, role);
            var service = new DocumentDeletionService(app, actor, new DeleteDocumentValidator());
            var reader = new DocumentReader(docs);
            Assert.Single(await reader.GetDocumentsForCaseAsync(doc.CaseId));
            var result = await service.DeleteAsync(doc.CaseId, doc.Id, new("  Wrong file  "), default);
            Assert.Equal(200, result.StatusCode);
            app.ChangeTracker.Clear();
            var saved = await docs.Documents.IgnoreQueryFilters().SingleAsync(d => d.Id == doc.Id);
            Assert.True(saved.IsDeleted);
            Assert.Equal(owner.Id, saved.DeletedByUserId);
            Assert.Equal("Wrong file", saved.DeletedReason);
            Assert.Equal(DateTimeKind.Utc, saved.DeletedAt!.Value.Kind);
            var audit = await app.AuditLogs.SingleAsync(a => a.TargetId == doc.Id.ToString());
            Assert.Equal("DocumentDeleted", audit.Action);
            Assert.Equal(owner.Id.ToString(), audit.ActorId);
            Assert.Equal(saved.DeletedAt, audit.TimestampUtc);
            Assert.Contains("Wrong file", audit.Details);
            Assert.Contains("proof.pdf", audit.Details);
            var reset = await app.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
            Assert.Equal("Not uploaded", reset.Status);
            Assert.Null(reset.UploadedFileName);
            Assert.Empty(await reader.GetDocumentsForCaseAsync(doc.CaseId));
            var downloads = new DocumentService(docs, null!, null!, null!, actor, null!, null!);
            Assert.Equal(404, (await downloads.DownloadAsync(doc.CaseId, doc.Id, null)).StatusCode);
            Assert.Equal(404, (await downloads.DownloadAsync(doc.CaseId, doc.Id, 1)).StatusCode);
            Assert.Equal(404, (await service.DeleteAsync(doc.CaseId, doc.Id, new("again"), default)).StatusCode);
            docs.Documents.Add(new Document { CaseId = doc.CaseId, ChecklistItemId = item.Id, CreatedBy = owner.Id });
            await docs.SaveChangesAsync();
        }
        finally
        {
            await app.Database.EnsureDeletedAsync();
        }
    }
}
