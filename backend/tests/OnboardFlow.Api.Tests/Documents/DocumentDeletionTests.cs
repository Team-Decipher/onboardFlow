using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using OnboardFlow.Api.Controllers;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Services;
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

    [Fact]
    public async Task MissingIdentityAndNullBodyAreRejected()
    {
        var anonymous = new DocumentDeletionService(null!, new Actor(null, AppRoles.Administrator), new DeleteDocumentValidator());
        Assert.Equal(401, (await anonymous.DeleteAsync(Guid.NewGuid(), Guid.NewGuid(), null, default)).StatusCode);
        var admin = new DocumentDeletionService(null!, new Actor(Guid.NewGuid(), AppRoles.Administrator), new DeleteDocumentValidator());
        Assert.Equal(400, (await admin.DeleteAsync(Guid.NewGuid(), Guid.NewGuid(), null, default)).StatusCode);
    }

    // Pause after approval reads Pending but before it claims the step.
    private sealed class ApprovalGate : DbCommandInterceptor
    {
        public readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDATE \"ApprovalSteps\""))
            {
                Ready.TrySetResult();
                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
            return result;
        }
    }

    [Theory]
    [InlineData(AppRoles.Administrator, true, false)]
    [InlineData(AppRoles.OnboardingManager, false, false)]
    [InlineData(AppRoles.OnboardingManager, true, true)]
    public async Task DeletesAndAuditsInPostgres(string role, bool required, bool pending)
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
                DocumentName = "Proof", UploadedFileName = "proof.pdf", IsRequired = required,
                Status = pending ? "In review" : "Approved",
                OnboardingCase = new OnboardingCase
                {
                    Status = pending ? "In review" : "Completed",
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
            var gate = new ApprovalGate();
            await using var reviewerDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(testDb.ConnectionString).AddInterceptors(gate).Options);
            var step = new ApprovalStep
            {
                OnboardingCaseId = doc.CaseId, CaseChecklistItemId = item.Id,
                DocumentId = doc.Id, DocumentVersionId = doc.Versions.Single().Id,
                Reviewer = new User { FullName = "Reviewer", Email = "review@example.test", Role = AppRoles.Reviewer }
            };
            Task<ActionResult<ApproveStepResponseDto>>? approval = null;
            if (pending)
            {
                app.ApprovalSteps.Add(step);
                await app.SaveChangesAsync();
                // A decision already owns the step. Deletion must fail without a partial write.
                await using (var decision = await app.Database.BeginTransactionAsync())
                {
                    await app.Database.ExecuteSqlInterpolatedAsync(
                        $"""SELECT "Id" FROM "ApprovalSteps" WHERE "Id" = {step.Id} FOR UPDATE""");
                    await using var concurrentDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                        .UseNpgsql(testDb.ConnectionString).Options);
                    var deletion = new DocumentDeletionService(concurrentDb, new Actor(owner.Id, role), new DeleteDocumentValidator());
                    var conflict = await deletion.DeleteAsync(doc.CaseId, doc.Id, new("Wrong file"), default);
                    Assert.Equal(409, conflict.StatusCode);
                    Assert.True(await docs.Documents.AnyAsync(d => d.Id == doc.Id));
                    Assert.False(await app.AuditLogs.AnyAsync(a => a.TargetId == doc.Id.ToString()));
                    await decision.RollbackAsync();
                }

                var controller = new ApprovalStepsController(new ApprovalService(reviewerDb))
                {
                    ControllerContext = new ControllerContext
                    {
                        HttpContext = new DefaultHttpContext
                        {
                            User = new ClaimsPrincipal(new ClaimsIdentity(
                                [new Claim(ClaimTypes.NameIdentifier, step.ReviewerId.ToString())], "test"))
                        }
                    }
                };
                approval = controller.ApproveStep(step.Id);
                await gate.Ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
            }
            docs.ChangeTracker.Clear();
            app.ChangeTracker.Clear();

            var actor = new Actor(owner.Id, role);
            var service = new DocumentDeletionService(app, actor, new DeleteDocumentValidator());
            var reader = new DocumentReader(docs);
            Assert.Single(await reader.GetDocumentsForCaseAsync(doc.CaseId));
            try
            {
                var result = await service.DeleteAsync(doc.CaseId, doc.Id, new("  Wrong file  "), default);
                Assert.Equal(200, result.StatusCode);
            }
            finally
            {
                gate.Resume.TrySetResult();
            }
            app.ChangeTracker.Clear();
            if (approval is not null)
            {
                Assert.Equal(409, Assert.IsType<ConflictObjectResult>((await approval).Result).StatusCode);
                var cancelled = await app.ApprovalSteps.SingleAsync(s => s.Id == step.Id);
                Assert.Equal(ApprovalStepStatus.Cancelled, cancelled.Status);
                Assert.NotEqual(step.RowVersion, cancelled.RowVersion);
            }
            var parent = await app.OnboardingCases.SingleAsync(c => c.Id == doc.CaseId);
            Assert.Equal(required ? "In review" : "Completed", parent.Status);
            var saved = await docs.Documents.IgnoreQueryFilters().SingleAsync(d => d.Id == doc.Id);
            Assert.True(saved.IsDeleted);
            Assert.Equal(owner.Id, saved.DeletedByUserId);
            Assert.Equal("Wrong file", saved.DeletedReason);
            Assert.Equal(DateTimeKind.Utc, saved.DeletedAt!.Value.Kind);
            var audit = await app.AuditLogs.SingleAsync(a => a.TargetId == doc.Id.ToString());
            Assert.Equal("DocumentDeleted", audit.Action);
            Assert.Equal(owner.Id.ToString(), audit.ActorId);
            Assert.Equal(saved.DeletedAt, audit.TimestampUtc);
            Assert.Equal(owner.FullName, audit.ActorName);
            Assert.Equal(owner.Email, audit.ActorEmail);
            Assert.Equal("Deleted 'proof.pdf' from 'Proof'. Reason: Wrong file", audit.Details);
            var reset = await app.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
            Assert.Equal("Not uploaded", reset.Status);
            Assert.Null(reset.UploadedFileName);
            Assert.Empty(await reader.GetDocumentsForCaseAsync(doc.CaseId));
            var downloads = new DocumentService(docs, null!, null!, null!, actor, null!, null!);
            Assert.Equal(404, (await downloads.DownloadAsync(doc.CaseId, doc.Id, null)).StatusCode);
            Assert.Equal(404, (await downloads.DownloadAsync(doc.CaseId, doc.Id, 1)).StatusCode);
            Assert.Equal(404, (await downloads.GetVersionHistoryAsync(doc.CaseId, doc.Id)).StatusCode);
            var routing = new ApprovalRoutingService(app, reader);
            var stale = await routing.RouteDocumentToReviewerAsync(
                new(doc.CaseId, item.Id, doc.Id, doc.Versions.Single().Id, 1, "proof.pdf"));
            Assert.False(stale.HasDocument);
            Assert.False(await app.ApprovalSteps.AnyAsync(s => s.DocumentId == doc.Id && s.Status == ApprovalStepStatus.Pending));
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
