using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Repositories;
using OnboardFlow.Api.Modules.Approvals.Services;
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests.Approvals;

/// <summary>
/// PostgreSQL-backed concurrency, idempotency, and snapshot tests for US-32 &amp; US-33.
/// Runs against the configured PostgreSQL instance (ConnectionStrings__Default).
/// </summary>
[Collection("PostgreSqlSequentialApprovals")]
public sealed class SequentialApprovalPostgreSqlTests : IAsyncLifetime
{
    private static readonly SemaphoreSlim MigrationLock = new(1, 1);
    private static bool _migrated;

    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 12, 9, 14, 0, 0, TimeSpan.Zero);

    private readonly string? _connectionString;
    private readonly List<Guid> _createdCaseIds = new();
    private readonly List<Guid> _createdOrgIds = new();
    private readonly List<Guid> _createdClientTypeIds = new();
    private readonly List<Guid> _createdTemplateIds = new();
    private readonly List<Guid> _createdUserIds = new();

    public SequentialApprovalPostgreSqlTests()
    {
        _connectionString = ResolveConnectionString();
    }

    private sealed class FixedTimeProvider(DateTimeOffset nowUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => nowUtc;
    }

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (ResolveConnectionString() is null)
            {
                Skip = "PostgreSQL is not configured (set ConnectionStrings__Default to execute PostgreSQL tests).";
            }
        }
    }

    private static string? ResolveConnectionString()
    {
        var env = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env;
        }

        const string localDefault = "Host=localhost;Port=5432;Database=onboardflow;Username=onboardflow;Password=onboardflow;Timeout=2";
        try
        {
            using var conn = new NpgsqlConnection(localDefault);
            conn.Open();
            return localDefault;
        }
        catch
        {
            return null;
        }
    }

    private AppDbContext CreateDbContext()
    {
        var cs = _connectionString
            ?? throw new InvalidOperationException("PostgreSQL connection string is not configured.");
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(cs)
            .Options;
        return new AppDbContext(options);
    }

    public async Task InitializeAsync()
    {
        if (_connectionString is null)
        {
            return;
        }

        await MigrationLock.WaitAsync();
        try
        {
            if (!_migrated)
            {
                await using var db = CreateDbContext();
                await db.Database.MigrateAsync();
                _migrated = true;
            }
        }
        finally
        {
            MigrationLock.Release();
        }
    }

    public async Task DisposeAsync()
    {
        if (_connectionString is null)
        {
            return;
        }

        await using var db = CreateDbContext();

        if (_createdCaseIds.Count > 0)
        {
            await db.AuditLogs
                .Where(a => a.RelatedCaseId.HasValue && _createdCaseIds.Contains(a.RelatedCaseId.Value))
                .ExecuteDeleteAsync();

            await db.ApprovalSteps
                .Where(s => _createdCaseIds.Contains(s.OnboardingCaseId))
                .ExecuteDeleteAsync();

            await db.ApprovalWorkflowRuns
                .Where(r => _createdCaseIds.Contains(r.OnboardingCaseId))
                .ExecuteDeleteAsync();

            await db.OnboardingCases
                .Where(c => _createdCaseIds.Contains(c.Id))
                .ExecuteDeleteAsync();
        }

        if (_createdClientTypeIds.Count > 0)
        {
            await db.ClientTypes
                .Where(ct => _createdClientTypeIds.Contains(ct.Id))
                .ExecuteDeleteAsync();
        }

        if (_createdTemplateIds.Count > 0)
        {
            await db.ChecklistTemplates
                .Where(t => _createdTemplateIds.Contains(t.Id))
                .ExecuteDeleteAsync();
        }

        if (_createdUserIds.Count > 0)
        {
            await db.Users
                .Where(u => _createdUserIds.Contains(u.Id))
                .ExecuteDeleteAsync();
        }

        if (_createdOrgIds.Count > 0)
        {
            await db.ClientOrganisations
                .Where(o => _createdOrgIds.Contains(o.Id))
                .ExecuteDeleteAsync();
        }
    }

    private sealed record SeededScenario(
        User ClientUser,
        User ManagerUser,
        User Reviewer1,
        User Reviewer2,
        User Reviewer3,
        User ReplacementReviewer,
        ChecklistItem TemplateItem,
        OnboardingCase CaseEntity,
        OnboardingCaseItem ChecklistItem);

    private async Task<SeededScenario> SeedThreeStepScenarioAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var org = new ClientOrganisation
        {
            Id = Guid.NewGuid(),
            Name = $"PG Test Org {suffix}",
            Category = "Enterprise",
            ContactName = "Test Contact",
            ContactEmail = $"contact-{suffix}@pgtest.local"
        };

        var template = new ChecklistTemplate
        {
            Id = Guid.NewGuid(),
            Name = $"PG Workflow Template {suffix}",
            Version = "v1"
        };

        var clientType = new ClientType
        {
            Id = Guid.NewGuid(),
            Name = $"PG Enterprise {suffix}",
            DefaultChecklistTemplateId = template.Id
        };

        var templateItem = new ChecklistItem
        {
            Id = Guid.NewGuid(),
            ChecklistTemplateId = template.Id,
            DocumentName = "Signed Enterprise Agreement",
            IsRequired = true,
            OrderIndex = 1
        };

        var clientUser = new User
        {
            Id = Guid.NewGuid(),
            FullName = $"Client {suffix}",
            Email = $"client-{suffix}@pgtest.local",
            Role = AppRoles.Client,
            ClientOrganisationId = org.Id,
            IsActive = true
        };

        var managerUser = new User
        {
            Id = Guid.NewGuid(),
            FullName = $"Manager {suffix}",
            Email = $"manager-{suffix}@pgtest.local",
            Role = AppRoles.OnboardingManager,
            IsActive = true
        };

        var reviewer1 = new User
        {
            Id = Guid.NewGuid(),
            FullName = $"Legal Reviewer {suffix}",
            Email = $"r1-{suffix}@pgtest.local",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var reviewer2 = new User
        {
            Id = Guid.NewGuid(),
            FullName = $"Finance Reviewer {suffix}",
            Email = $"r2-{suffix}@pgtest.local",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var reviewer3 = new User
        {
            Id = Guid.NewGuid(),
            FullName = $"Final Reviewer {suffix}",
            Email = $"r3-{suffix}@pgtest.local",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var replacementReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = $"Replacement Reviewer {suffix}",
            Email = $"rep-{suffix}@pgtest.local",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var templateSteps = new[]
        {
            new ChecklistItemApprovalStep
            {
                Id = Guid.NewGuid(),
                ChecklistItemId = templateItem.Id,
                SequenceOrder = 1,
                StepName = "Legal review",
                ReviewerId = reviewer1.Id,
                DueInDays = 2
            },
            new ChecklistItemApprovalStep
            {
                Id = Guid.NewGuid(),
                ChecklistItemId = templateItem.Id,
                SequenceOrder = 2,
                StepName = "Finance review",
                ReviewerId = reviewer2.Id,
                DueInDays = 3
            },
            new ChecklistItemApprovalStep
            {
                Id = Guid.NewGuid(),
                ChecklistItemId = templateItem.Id,
                SequenceOrder = 3,
                StepName = "Final approval",
                ReviewerId = reviewer3.Id,
                DueInDays = 1
            }
        };

        var caseId = Guid.NewGuid();
        var item = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseId,
            ChecklistItemId = templateItem.Id,
            DocumentName = templateItem.DocumentName,
            IsRequired = true,
            OrderIndex = 1,
            Status = OnboardingItemStatuses.Missing,
            AssignedReviewerId = reviewer1.Id,
            ReviewerName = reviewer1.FullName,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(10)
        };

        var onboardingCase = new OnboardingCase
        {
            Id = caseId,
            ReferenceCode = $"PG-{suffix}",
            ClientOrganisationId = org.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = managerUser.Id,
            TargetCompletionDate = FixedNowUtc.UtcDateTime.Date.AddDays(14),
            Status = "In review",
            Items = new List<OnboardingCaseItem> { item }
        };

        _createdOrgIds.Add(org.Id);
        _createdTemplateIds.Add(template.Id);
        _createdClientTypeIds.Add(clientType.Id);
        _createdUserIds.AddRange([clientUser.Id, managerUser.Id, reviewer1.Id, reviewer2.Id, reviewer3.Id, replacementReviewer.Id]);
        _createdCaseIds.Add(caseId);

        await using var db = CreateDbContext();
        db.ClientOrganisations.Add(org);
        db.ChecklistTemplates.Add(template);
        db.ClientTypes.Add(clientType);
        db.ChecklistItems.Add(templateItem);
        db.ChecklistItemApprovalSteps.AddRange(templateSteps);
        db.Users.AddRange(clientUser, managerUser, reviewer1, reviewer2, reviewer3, replacementReviewer);
        db.OnboardingCases.Add(onboardingCase);
        await db.SaveChangesAsync();

        return new SeededScenario(
            clientUser,
            managerUser,
            reviewer1,
            reviewer2,
            reviewer3,
            replacementReviewer,
            templateItem,
            onboardingCase,
            item);
    }

    [PostgresFact]
    public async Task ReassignmentAdvancesRowVersion_AndRacingWithApprovalIsMutuallyExclusiveInPostgres()
    {
        var clock = new FixedTimeProvider(FixedNowUtc);

        // Part 1: Deterministic check that reassignment advances RowVersion and blocks stale approval/reassignment.
        var det = await SeedThreeStepScenarioAsync();
        Guid detStepId;
        Guid initialRowVersion;
        await using (var routeDb = CreateDbContext())
        {
            var routed = await new ApprovalRoutingService(routeDb, timeProvider: clock)
                .RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                    CaseId: det.CaseEntity.Id,
                    ChecklistItemId: det.ChecklistItem.Id,
                    DocumentId: Guid.NewGuid(),
                    DocumentVersionId: Guid.NewGuid(),
                    DocumentVersionNumber: 1,
                    ActorId: det.ClientUser.Id,
                    ActorName: det.ClientUser.FullName,
                    ActorRole: AppRoles.Client));
            Assert.True(routed.Routed);
            detStepId = routed.ApprovalStep!.Id;
            initialRowVersion = (await routeDb.ApprovalSteps.AsNoTracking().SingleAsync(s => s.Id == detStepId)).RowVersion;
        }

        await using (var reassignDb = CreateDbContext())
        {
            var reassignService = new ApprovalReassignmentService(new ApprovalReassignmentRepository(reassignDb), clock);
            var reassignResult = await reassignService.ReassignReviewerAsync(new ReassignReviewerCommand(
                ApprovalStepId: detStepId,
                NewReviewerId: det.ReplacementReviewer.Id,
                ActorUserId: det.ManagerUser.Id,
                ActorName: det.ManagerUser.FullName,
                ActorEmail: det.ManagerUser.Email,
                ActorRole: AppRoles.OnboardingManager));
            Assert.Equal(ReassignReviewerOutcome.Succeeded, reassignResult.Outcome);
        }

        await using (var verifyDb = CreateDbContext())
        {
            var updatedStep = await verifyDb.ApprovalSteps.AsNoTracking().SingleAsync(s => s.Id == detStepId);
            Assert.Equal(det.ReplacementReviewer.Id, updatedStep.ReviewerId);
            Assert.NotEqual(initialRowVersion, updatedStep.RowVersion);

            // Stale RowVersion cannot conditionally reassign even if expected reviewer matches.
            var repo = new ApprovalReassignmentRepository(verifyDb);
            var staleReassign = await repo.TryConditionalReassignStepAsync(
                detStepId,
                det.ReplacementReviewer.Id,
                det.Reviewer1.Id,
                FixedNowUtc.UtcDateTime,
                expectedRowVersion: initialRowVersion);
            Assert.False(staleReassign);

            // Previous reviewer can no longer approve.
            var staleApprove = await new ApprovalService(verifyDb, clock).ApproveStepAsync(new ApproveStepCommand(
                ApprovalStepId: detStepId,
                ReviewerUserId: det.Reviewer1.Id,
                ActorName: det.Reviewer1.FullName,
                ActorRole: AppRoles.Reviewer));
            Assert.NotEqual(ApproveStepOutcome.Approved, staleApprove.Outcome);
        }

        // Part 2: Real concurrent PostgreSQL race between ApproveStepAsync (Reviewer 1) and ReassignReviewerAsync (R1 -> Replacement).
        for (var round = 0; round < 3; round++)
        {
            var scenario = await SeedThreeStepScenarioAsync();
            Guid step1Id;
            await using (var routeDb = CreateDbContext())
            {
                var routed = await new ApprovalRoutingService(routeDb, timeProvider: clock)
                    .RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                        CaseId: scenario.CaseEntity.Id,
                        ChecklistItemId: scenario.ChecklistItem.Id,
                        DocumentId: Guid.NewGuid(),
                        DocumentVersionId: Guid.NewGuid(),
                        DocumentVersionNumber: 1,
                        ActorId: scenario.ClientUser.Id,
                        ActorName: scenario.ClientUser.FullName,
                        ActorRole: AppRoles.Client));
                Assert.True(routed.Routed);
                step1Id = routed.ApprovalStep!.Id;
            }

            var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var approveTask = Task.Run(async () =>
            {
                await using var db = CreateDbContext();
                var svc = new ApprovalService(db, clock);
                await barrier.Task;
                return await svc.ApproveStepAsync(new ApproveStepCommand(
                    ApprovalStepId: step1Id,
                    ReviewerUserId: scenario.Reviewer1.Id,
                    Comment: "Looks good",
                    ActorName: scenario.Reviewer1.FullName,
                    ActorEmail: scenario.Reviewer1.Email,
                    ActorRole: AppRoles.Reviewer));
            });

            var reassignTask = Task.Run(async () =>
            {
                await using var db = CreateDbContext();
                var svc = new ApprovalReassignmentService(new ApprovalReassignmentRepository(db), clock);
                await barrier.Task;
                return await svc.ReassignReviewerAsync(new ReassignReviewerCommand(
                    ApprovalStepId: step1Id,
                    NewReviewerId: scenario.ReplacementReviewer.Id,
                    ActorUserId: scenario.ManagerUser.Id,
                    ActorName: scenario.ManagerUser.FullName,
                    ActorEmail: scenario.ManagerUser.Email,
                    ActorRole: AppRoles.OnboardingManager));
            });

            barrier.SetResult();
            var approveResult = await approveTask;
            var reassignResult = await reassignTask;

            var approveWon = approveResult.Outcome == ApproveStepOutcome.Approved;
            var reassignWon = reassignResult.Outcome == ReassignReviewerOutcome.Succeeded;

            // Strict mutual exclusion: exactly one operation wins in PostgreSQL.
            Assert.True(approveWon ^ reassignWon,
                $"Expected strict mutual exclusion on round {round}, got approve={approveResult.Outcome}, reassign={reassignResult.Outcome}");

            await using var checkDb = CreateDbContext();
            var step = await checkDb.ApprovalSteps.AsNoTracking().SingleAsync(s => s.Id == step1Id);
            var actions = await checkDb.ApprovalActions.AsNoTracking().Where(a => a.ApprovalStepId == step1Id).ToListAsync();

            if (approveWon)
            {
                Assert.Equal(ReassignReviewerOutcome.Conflict, reassignResult.Outcome);
                Assert.Equal(ApprovalStepStatus.Approved, step.Status);
                Assert.Equal(scenario.Reviewer1.Id, step.ReviewerId);
                Assert.Single(actions);
            }
            else
            {
                Assert.Contains(approveResult.Outcome, new[] { ApproveStepOutcome.Conflict, ApproveStepOutcome.Forbidden });
                Assert.Equal(ApprovalStepStatus.Pending, step.Status);
                Assert.Equal(scenario.ReplacementReviewer.Id, step.ReviewerId);
                Assert.Empty(actions);
            }
        }
    }

    [PostgresFact]
    public async Task ReassignmentRacingWithRejection_IsMutuallyExclusiveInPostgres()
    {
        var clock = new FixedTimeProvider(FixedNowUtc);

        // Test RejectStepAsync, ReturnForCorrectionAsync, and RejectDocumentAsync racing with reassignment.
        foreach (var mode in new[] { "RejectStep", "ReturnForCorrection", "RejectDocument" })
        {
            var scenario = await SeedThreeStepScenarioAsync();
            Guid step1Id;
            await using (var routeDb = CreateDbContext())
            {
                var routed = await new ApprovalRoutingService(routeDb, timeProvider: clock)
                    .RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                        CaseId: scenario.CaseEntity.Id,
                        ChecklistItemId: scenario.ChecklistItem.Id,
                        DocumentId: Guid.NewGuid(),
                        DocumentVersionId: Guid.NewGuid(),
                        DocumentVersionNumber: 1,
                        ActorId: scenario.ClientUser.Id,
                        ActorName: scenario.ClientUser.FullName,
                        ActorRole: AppRoles.Client));
                Assert.True(routed.Routed);
                step1Id = routed.ApprovalStep!.Id;
            }

            var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var rejectTask = Task.Run(async () =>
            {
                await using var db = CreateDbContext();
                var svc = new ApprovalDecisionService(db, timeProvider: clock);
                await barrier.Task;

                return mode switch
                {
                    "ReturnForCorrection" => (await svc.ReturnForCorrectionAsync(
                        step1Id,
                        scenario.Reviewer1.Id,
                        scenario.Reviewer1.FullName,
                        scenario.Reviewer1.Email,
                        AppRoles.Reviewer,
                        new ReturnForCorrectionRequestDto { Reason = "Missing signature" })).Outcome,
                    "RejectDocument" => (await svc.RejectDocumentAsync(
                        step1Id,
                        scenario.Reviewer1.Id,
                        scenario.Reviewer1.FullName,
                        scenario.Reviewer1.Email,
                        AppRoles.Reviewer,
                        new RejectDocumentRequestDto { RejectionComment = "Invalid document" })).Outcome,
                    _ => (await svc.RejectStepAsync(
                        step1Id,
                        scenario.Reviewer1.Id,
                        scenario.Reviewer1.FullName,
                        scenario.Reviewer1.Email,
                        AppRoles.Reviewer,
                        new RejectApprovalStepRequestDto { Reason = "Invalid clause" })).Outcome
                };
            });

            var reassignTask = Task.Run(async () =>
            {
                await using var db = CreateDbContext();
                var svc = new ApprovalReassignmentService(new ApprovalReassignmentRepository(db), clock);
                await barrier.Task;
                return await svc.ReassignReviewerAsync(new ReassignReviewerCommand(
                    ApprovalStepId: step1Id,
                    NewReviewerId: scenario.ReplacementReviewer.Id,
                    ActorUserId: scenario.ManagerUser.Id,
                    ActorName: scenario.ManagerUser.FullName,
                    ActorEmail: scenario.ManagerUser.Email,
                    ActorRole: AppRoles.OnboardingManager));
            });

            barrier.SetResult();
            var rejectOutcome = await rejectTask;
            var reassignResult = await reassignTask;

            var rejectWon = rejectOutcome == ApprovalDecisionOutcome.Succeeded;
            var reassignWon = reassignResult.Outcome == ReassignReviewerOutcome.Succeeded;

            Assert.True(rejectWon ^ reassignWon,
                $"Expected strict mutual exclusion (mode={mode}), got reject={rejectOutcome}, reassign={reassignResult.Outcome}");

            await using var checkDb = CreateDbContext();
            var step = await checkDb.ApprovalSteps.AsNoTracking().SingleAsync(s => s.Id == step1Id);
            var item = await checkDb.OnboardingCaseItems.AsNoTracking().SingleAsync(i => i.Id == scenario.ChecklistItem.Id);
            var actions = await checkDb.ApprovalActions.AsNoTracking().Where(a => a.ApprovalStepId == step1Id).ToListAsync();

            if (rejectWon)
            {
                Assert.Equal(ReassignReviewerOutcome.Conflict, reassignResult.Outcome);
                Assert.Equal(ApprovalStepStatus.Rejected, step.Status);
                var expectedItemStatus = mode == "RejectDocument"
                    ? OnboardingItemStatuses.Rejected
                    : OnboardingItemStatuses.NeedsCorrection;
                Assert.Equal(expectedItemStatus, item.Status);
                Assert.Single(actions);
            }
            else
            {
                Assert.Contains(rejectOutcome, new[] { ApprovalDecisionOutcome.Conflict, ApprovalDecisionOutcome.Forbidden });
                Assert.Equal(ApprovalStepStatus.Pending, step.Status);
                Assert.Equal(scenario.ReplacementReviewer.Id, step.ReviewerId);
                Assert.Equal(OnboardingItemStatuses.InReview, item.Status);
                Assert.Empty(actions);
            }
        }
    }

    [PostgresFact]
    public async Task ConcurrentFirstRouting_EnforcedByPostgresUniqueIndexes_CreatesSingleRunAndStep1()
    {
        var clock = new FixedTimeProvider(FixedNowUtc);
        var scenario = await SeedThreeStepScenarioAsync();
        var docId = Guid.NewGuid();
        var docVersionId = Guid.NewGuid();

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<RouteDocumentResult> LaunchRoute() => Task.Run(async () =>
        {
            await using var db = CreateDbContext();
            var svc = new ApprovalRoutingService(db, timeProvider: clock);
            await barrier.Task;
            return await svc.RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                CaseId: scenario.CaseEntity.Id,
                ChecklistItemId: scenario.ChecklistItem.Id,
                DocumentId: docId,
                DocumentVersionId: docVersionId,
                DocumentVersionNumber: 1,
                ActorId: scenario.ClientUser.Id,
                ActorName: scenario.ClientUser.FullName,
                ActorRole: AppRoles.Client));
        });

        var tasks = new[] { LaunchRoute(), LaunchRoute(), LaunchRoute() };
        barrier.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.True(r.Routed));
        Assert.Equal(1, results.Count(r => !r.AlreadyRouted));
        Assert.Equal(2, results.Count(r => r.AlreadyRouted));
        Assert.Single(results.Select(r => r.ApprovalStep!.Id).Distinct());

        await using var verifyDb = CreateDbContext();
        var runs = await verifyDb.ApprovalWorkflowRuns
            .Include(r => r.SnapshotSteps)
            .Include(r => r.Steps)
            .Where(r => r.CaseChecklistItemId == scenario.ChecklistItem.Id)
            .ToListAsync();
        var steps = await verifyDb.ApprovalSteps
            .Where(s => s.CaseChecklistItemId == scenario.ChecklistItem.Id)
            .ToListAsync();

        var run = Assert.Single(runs);
        Assert.Equal(3, run.SnapshotSteps.Count);
        Assert.Single(run.Steps);
        var step1 = Assert.Single(steps);
        Assert.Equal(run.Id, step1.ApprovalWorkflowRunId);
        Assert.Equal(1, step1.SequenceOrder);
    }

    [PostgresFact]
    public async Task RepeatedRoutingAfterPromotion_AndPartialUniqueIndex_PreventDuplicatePendingStepsAndAllowNewVersion()
    {
        var clock = new FixedTimeProvider(FixedNowUtc);
        var scenario = await SeedThreeStepScenarioAsync();
        var docId = Guid.NewGuid();
        var v1Id = Guid.NewGuid();
        var v2Id = Guid.NewGuid();

        Guid step1Id;
        await using (var db = CreateDbContext())
        {
            var r = await new ApprovalRoutingService(db, timeProvider: clock)
                .RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                    CaseId: scenario.CaseEntity.Id,
                    ChecklistItemId: scenario.ChecklistItem.Id,
                    DocumentId: docId,
                    DocumentVersionId: v1Id,
                    DocumentVersionNumber: 1,
                    ActorId: scenario.ClientUser.Id,
                    ActorName: scenario.ClientUser.FullName,
                    ActorRole: AppRoles.Client));
            Assert.True(r.Routed);
            Assert.False(r.AlreadyRouted);
            step1Id = r.ApprovalStep!.Id;
        }

        // Approve Step 1 -> promotes to Step 2 Pending.
        Guid step2Id;
        await using (var db = CreateDbContext())
        {
            var approve = await new ApprovalService(db, clock).ApproveStepAsync(new ApproveStepCommand(
                ApprovalStepId: step1Id,
                ReviewerUserId: scenario.Reviewer1.Id,
                ActorName: scenario.Reviewer1.FullName,
                ActorRole: AppRoles.Reviewer));
            Assert.Equal(ApproveStepOutcome.Approved, approve.Outcome);
            step2Id = approve.Response!.NextStep!.ApprovalStepId;
        }

        // Retry routing v1 after promotion -> returns Step 2 (AlreadyRouted = true), no duplicate Step 1.
        await using (var db = CreateDbContext())
        {
            var retry = await new ApprovalRoutingService(db, timeProvider: clock)
                .RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                    CaseId: scenario.CaseEntity.Id,
                    ChecklistItemId: scenario.ChecklistItem.Id,
                    DocumentId: docId,
                    DocumentVersionId: v1Id,
                    DocumentVersionNumber: 1,
                    ActorId: scenario.ClientUser.Id,
                    ActorName: scenario.ClientUser.FullName,
                    ActorRole: AppRoles.Client));
            Assert.True(retry.Routed);
            Assert.True(retry.AlreadyRouted);
            Assert.Equal(step2Id, retry.ApprovalStep!.Id);
            Assert.Equal(2, retry.ApprovalStep.SequenceOrder);
        }

        // Verify PostgreSQL partial unique index directly blocks inserting a second Pending step for v1.
        await using (var db = CreateDbContext())
        {
            db.ApprovalSteps.Add(new ApprovalStep
            {
                Id = Guid.NewGuid(),
                CaseChecklistItemId = scenario.ChecklistItem.Id,
                OnboardingCaseId = scenario.CaseEntity.Id,
                DocumentId = docId,
                DocumentVersionId = v1Id,
                DocumentVersionNumber = 1,
                ReviewerId = scenario.Reviewer1.Id,
                SequenceOrder = 1,
                TotalSteps = 3,
                StepName = "Duplicate Step 1",
                Status = ApprovalStepStatus.Pending,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = FixedNowUtc.UtcDateTime,
                UpdatedAtUtc = FixedNowUtc.UtcDateTime
            });

            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            var pgEx = Assert.IsType<PostgresException>(ex.InnerException);
            Assert.Equal(PostgresErrorCodes.UniqueViolation, pgEx.SqlState);
        }

        // Reject Step 2 on v1 and route a NEW version v2 -> starts a new ApprovalWorkflowRun at Step 1.
        await using (var db = CreateDbContext())
        {
            var reject = await new ApprovalDecisionService(db, timeProvider: clock)
                .RejectStepAsync(
                    step2Id,
                    scenario.Reviewer2.Id,
                    scenario.Reviewer2.FullName,
                    scenario.Reviewer2.Email,
                    AppRoles.Reviewer,
                    new RejectApprovalStepRequestDto { Reason = "Needs updated fee schedule" });
            Assert.Equal(ApprovalDecisionOutcome.Succeeded, reject.Outcome);

            var v2Route = await new ApprovalRoutingService(db, timeProvider: clock)
                .RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                    CaseId: scenario.CaseEntity.Id,
                    ChecklistItemId: scenario.ChecklistItem.Id,
                    DocumentId: docId,
                    DocumentVersionId: v2Id,
                    DocumentVersionNumber: 2,
                    ActorId: scenario.ClientUser.Id,
                    ActorName: scenario.ClientUser.FullName,
                    ActorRole: AppRoles.Client));
            Assert.True(v2Route.Routed);
            Assert.False(v2Route.AlreadyRouted);
            Assert.Equal(1, v2Route.ApprovalStep!.SequenceOrder);
            Assert.Equal(scenario.Reviewer1.Id, v2Route.ApprovalStep.ReviewerId);
        }

        await using (var verifyDb = CreateDbContext())
        {
            Assert.Equal(2, await verifyDb.ApprovalWorkflowRuns.CountAsync(r => r.CaseChecklistItemId == scenario.ChecklistItem.Id));
            Assert.Equal(3, await verifyDb.ApprovalSteps.CountAsync(s => s.CaseChecklistItemId == scenario.ChecklistItem.Id));
        }
    }

    [PostgresFact]
    public async Task MidReviewTemplateEditInPostgres_UsesPinnedSnapshotForPromotionAndQueueHints()
    {
        var clock = new FixedTimeProvider(FixedNowUtc);
        var scenario = await SeedThreeStepScenarioAsync();
        var docId = Guid.NewGuid();
        var v1Id = Guid.NewGuid();

        Guid step1Id;
        await using (var db = CreateDbContext())
        {
            var routed = await new ApprovalRoutingService(db, timeProvider: clock)
                .RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                    CaseId: scenario.CaseEntity.Id,
                    ChecklistItemId: scenario.ChecklistItem.Id,
                    DocumentId: docId,
                    DocumentVersionId: v1Id,
                    DocumentVersionNumber: 1,
                    ActorId: scenario.ClientUser.Id,
                    ActorName: scenario.ClientUser.FullName,
                    ActorRole: AppRoles.Client));
            Assert.True(routed.Routed);
            step1Id = routed.ApprovalStep!.Id;
        }

        // Delete template Steps 2 and 3 in Postgres mid-review.
        await using (var db = CreateDbContext())
        {
            await db.ChecklistItemApprovalSteps
                .Where(s => s.ChecklistItemId == scenario.TemplateItem.Id && s.SequenceOrder > 1)
                .ExecuteDeleteAsync();
        }

        // Queue and task detail hints for Reviewer 1 still show Step 1 of 3 with next step "Finance review".
        await using (var db = CreateDbContext())
        {
            var queueService = new ReviewerQueueService(db, timeProvider: clock);
            var queue = await queueService.GetMyQueueAsync(scenario.Reviewer1.Id, new ReviewerQueueQuery());
            var item = Assert.Single(queue.Items, i => i.ApprovalStepId == step1Id);
            Assert.Equal(1, item.SequenceOrder);
            Assert.Equal(3, item.TotalSteps);
            Assert.Equal("Legal review", item.StepName);

            var detailResult = await queueService.GetMyQueueItemDetailAsync(scenario.Reviewer1.Id, step1Id);
            Assert.Equal(ReviewTaskAccessOutcome.Found, detailResult.Outcome);
            Assert.NotNull(detailResult.Task);
            Assert.Equal(1, detailResult.Task!.StepNumber);
            Assert.Equal(3, detailResult.Task.TotalSteps);
            Assert.Equal("Legal review", detailResult.Task.StepName);
            Assert.Equal("Finance review", detailResult.Task.NextStepName);
        }

        // Approving Step 1 promotes to Step 2 ("Finance review") from the pinned snapshot in Postgres.
        await using (var db = CreateDbContext())
        {
            var approve = await new ApprovalService(db, clock).ApproveStepAsync(new ApproveStepCommand(
                ApprovalStepId: step1Id,
                ReviewerUserId: scenario.Reviewer1.Id,
                ActorName: scenario.Reviewer1.FullName,
                ActorRole: AppRoles.Reviewer));
            Assert.Equal(ApproveStepOutcome.Approved, approve.Outcome);
            Assert.False(approve.Response!.IsFinalApproval);
            Assert.NotNull(approve.Response.NextStep);
            Assert.Equal(2, approve.Response.NextStep!.StepNumber);
            Assert.Equal(3, approve.Response.NextStep.TotalSteps);
            Assert.Equal("Finance review", approve.Response.NextStep.StepName);
            Assert.Equal(scenario.Reviewer2.Id, approve.Response.NextStep.ReviewerId);
        }
    }

    [PostgresFact]
    public async Task ConcurrentFinalApprovalsOnLastTwoRequiredDocuments_AlwaysMarksCaseCompletedInPostgres()
    {
        var clock = new FixedTimeProvider(FixedNowUtc);

        for (var round = 0; round < 5; round++)
        {
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var org = new ClientOrganisation
            {
                Id = Guid.NewGuid(),
                Name = $"PG Concurrent Close Org {suffix}",
                Category = "Enterprise",
                ContactName = "Close Contact",
                ContactEmail = $"close-{suffix}@pgtest.local"
            };
            var template = new ChecklistTemplate
            {
                Id = Guid.NewGuid(),
                Name = $"PG Concurrent Close Template {suffix}",
                Version = "v1"
            };
            var clientType = new ClientType
            {
                Id = Guid.NewGuid(),
                Name = $"PG Close Type {suffix}",
                DefaultChecklistTemplateId = template.Id
            };
            var tmplItemA = new ChecklistItem
            {
                Id = Guid.NewGuid(),
                ChecklistTemplateId = template.Id,
                DocumentName = "Signed MSA",
                IsRequired = true,
                OrderIndex = 1
            };
            var tmplItemB = new ChecklistItem
            {
                Id = Guid.NewGuid(),
                ChecklistTemplateId = template.Id,
                DocumentName = "Certificate of Incorporation",
                IsRequired = true,
                OrderIndex = 2
            };
            var clientUser = new User
            {
                Id = Guid.NewGuid(),
                FullName = $"Client {suffix}",
                Email = $"c-{suffix}@pgtest.local",
                Role = AppRoles.Client,
                ClientOrganisationId = org.Id,
                IsActive = true
            };
            var managerUser = new User
            {
                Id = Guid.NewGuid(),
                FullName = $"Manager {suffix}",
                Email = $"m-{suffix}@pgtest.local",
                Role = AppRoles.OnboardingManager,
                IsActive = true
            };
            var reviewerA = new User
            {
                Id = Guid.NewGuid(),
                FullName = $"Reviewer A {suffix}",
                Email = $"ra-{suffix}@pgtest.local",
                Role = AppRoles.Reviewer,
                IsActive = true
            };
            var reviewerB = new User
            {
                Id = Guid.NewGuid(),
                FullName = $"Reviewer B {suffix}",
                Email = $"rb-{suffix}@pgtest.local",
                Role = AppRoles.Reviewer,
                IsActive = true
            };

            var caseId = Guid.NewGuid();
            var itemA = new OnboardingCaseItem
            {
                Id = Guid.NewGuid(),
                OnboardingCaseId = caseId,
                ChecklistItemId = tmplItemA.Id,
                DocumentName = tmplItemA.DocumentName,
                IsRequired = true,
                OrderIndex = 1,
                Status = OnboardingItemStatuses.InReview,
                AssignedReviewerId = reviewerA.Id,
                ReviewerName = reviewerA.FullName,
                DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(5)
            };
            var itemB = new OnboardingCaseItem
            {
                Id = Guid.NewGuid(),
                OnboardingCaseId = caseId,
                ChecklistItemId = tmplItemB.Id,
                DocumentName = tmplItemB.DocumentName,
                IsRequired = true,
                OrderIndex = 2,
                Status = OnboardingItemStatuses.InReview,
                AssignedReviewerId = reviewerB.Id,
                ReviewerName = reviewerB.FullName,
                DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(5)
            };
            var onboardingCase = new OnboardingCase
            {
                Id = caseId,
                ReferenceCode = $"PGC-{suffix}",
                ClientOrganisationId = org.Id,
                ClientTypeId = clientType.Id,
                OwnerUserId = managerUser.Id,
                TargetCompletionDate = FixedNowUtc.UtcDateTime.Date.AddDays(10),
                Status = "In review",
                Items = new List<OnboardingCaseItem> { itemA, itemB }
            };

            _createdOrgIds.Add(org.Id);
            _createdTemplateIds.Add(template.Id);
            _createdClientTypeIds.Add(clientType.Id);
            _createdUserIds.AddRange([clientUser.Id, managerUser.Id, reviewerA.Id, reviewerB.Id]);
            _createdCaseIds.Add(caseId);

            await using (var seedDb = CreateDbContext())
            {
                seedDb.ClientOrganisations.Add(org);
                seedDb.ChecklistTemplates.Add(template);
                seedDb.ClientTypes.Add(clientType);
                seedDb.ChecklistItems.AddRange(tmplItemA, tmplItemB);
                seedDb.Users.AddRange(clientUser, managerUser, reviewerA, reviewerB);
                seedDb.OnboardingCases.Add(onboardingCase);
                await seedDb.SaveChangesAsync();
            }

            Guid stepAId;
            Guid stepBId;
            await using (var routeDb = CreateDbContext())
            {
                var routing = new ApprovalRoutingService(routeDb, timeProvider: clock);
                var rA = await routing.RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                    CaseId: caseId,
                    ChecklistItemId: itemA.Id,
                    DocumentId: Guid.NewGuid(),
                    DocumentVersionId: Guid.NewGuid(),
                    DocumentVersionNumber: 1,
                    ActorId: clientUser.Id,
                    ActorName: clientUser.FullName,
                    ActorRole: AppRoles.Client));
                var rB = await routing.RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                    CaseId: caseId,
                    ChecklistItemId: itemB.Id,
                    DocumentId: Guid.NewGuid(),
                    DocumentVersionId: Guid.NewGuid(),
                    DocumentVersionNumber: 1,
                    ActorId: clientUser.Id,
                    ActorName: clientUser.FullName,
                    ActorRole: AppRoles.Client));
                Assert.True(rA.Routed);
                Assert.True(rB.Routed);
                stepAId = rA.ApprovalStep!.Id;
                stepBId = rB.ApprovalStep!.Id;
            }

            var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var approveATask = Task.Run(async () =>
            {
                await using var db = CreateDbContext();
                var svc = new ApprovalService(db, clock);
                await barrier.Task;
                return await svc.ApproveStepAsync(new ApproveStepCommand(
                    ApprovalStepId: stepAId,
                    ReviewerUserId: reviewerA.Id,
                    ActorName: reviewerA.FullName,
                    ActorEmail: reviewerA.Email,
                    ActorRole: AppRoles.Reviewer));
            });

            var approveBTask = Task.Run(async () =>
            {
                await using var db = CreateDbContext();
                var svc = new ApprovalService(db, clock);
                await barrier.Task;
                return await svc.ApproveStepAsync(new ApproveStepCommand(
                    ApprovalStepId: stepBId,
                    ReviewerUserId: reviewerB.Id,
                    ActorName: reviewerB.FullName,
                    ActorEmail: reviewerB.Email,
                    ActorRole: AppRoles.Reviewer));
            });

            barrier.SetResult();
            var resA = await approveATask;
            var resB = await approveBTask;

            Assert.Equal(ApproveStepOutcome.Approved, resA.Outcome);
            Assert.Equal(ApproveStepOutcome.Approved, resB.Outcome);
            Assert.True(resA.Response!.IsFinalApproval);
            Assert.True(resB.Response!.IsFinalApproval);

            // Exactly one of the two serialized transactions must observe both required items approved and mark the case complete.
            Assert.True(resA.Response.CaseCompleted ^ resB.Response.CaseCompleted,
                $"Expected exactly one transaction to complete the case on round {round}, got A={resA.Response.CaseCompleted}, B={resB.Response.CaseCompleted}");

            await using var verifyDb = CreateDbContext();
            var persistedCase = await verifyDb.OnboardingCases
                .AsNoTracking()
                .Include(c => c.Items)
                .SingleAsync(c => c.Id == caseId);

            Assert.Equal("Completed", persistedCase.Status);
            Assert.All(persistedCase.Items, i => Assert.Equal(OnboardingItemStatuses.Approved, i.Status));
        }
    }

    [PostgresFact]
    public async Task UpgradePathMigration_BackfillsExistingInProgressReviews_AndProtectsAgainstPostMigrationTemplateEdits()
    {
        var clock = new FixedTimeProvider(FixedNowUtc);
        var baseBuilder = new NpgsqlConnectionStringBuilder(_connectionString!);
        var tempDbName = $"onboardflow_upg_{Guid.NewGuid():N}"[..32];

        var adminBuilder = new NpgsqlConnectionStringBuilder(baseBuilder.ConnectionString)
        {
            Database = "postgres"
        };
        var tempBuilder = new NpgsqlConnectionStringBuilder(baseBuilder.ConnectionString)
        {
            Database = tempDbName
        };

        await using (var adminConn = new NpgsqlConnection(adminBuilder.ConnectionString))
        {
            await adminConn.OpenAsync();
            await using var createCmd = adminConn.CreateCommand();
            createCmd.CommandText = $@"CREATE DATABASE ""{tempDbName}""";
            await createCmd.ExecuteNonQueryAsync();
        }

        try
        {
            var tempOptions = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(tempBuilder.ConnectionString)
                .Options;

            // 1. Migrate temp database ONLY up to the pre-snapshot migration (20261209120316_AddSequentialApprovalWorkflow).
            await using (var preDb = new AppDbContext(tempOptions))
            {
                var migrator = preDb.Database.GetService<IMigrator>();
                await migrator.MigrateAsync("20261209120316_AddSequentialApprovalWorkflow");
            }

            // 2. Seed two in-progress reviews BEFORE the snapshot migration runs:
            //    - multiStepItem: 3-step template configured; Step 1 is Pending.
            //    - legacyItem: NO template steps configured; single-step legacy ApprovalStep is Pending.
            var orgId = Guid.NewGuid();
            var templateId = Guid.NewGuid();
            var clientTypeId = Guid.NewGuid();
            var multiTemplateItemId = Guid.NewGuid();
            var legacyTemplateItemId = Guid.NewGuid();
            var managerId = Guid.NewGuid();
            var r1Id = Guid.NewGuid();
            var r2Id = Guid.NewGuid();
            var r3Id = Guid.NewGuid();
            var caseId = Guid.NewGuid();
            var multiCaseItemId = Guid.NewGuid();
            var legacyCaseItemId = Guid.NewGuid();
            var multiDocId = Guid.NewGuid();
            var multiVersionId = Guid.NewGuid();
            var multiStep1Id = Guid.NewGuid();
            var legacyStep1Id = Guid.NewGuid();
            var now = FixedNowUtc.UtcDateTime;

            await using (var conn = new NpgsqlConnection(tempBuilder.ConnectionString))
            {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    INSERT INTO ""ClientOrganisations"" (""Id"", ""Name"", ""Category"", ""ContactName"", ""ContactEmail"", ""CreatedAtUtc"")
                    VALUES (@orgId, 'Upgrade Org', 'Enterprise', 'Owner', 'owner@upg.local', @now);

                    INSERT INTO ""ChecklistTemplates"" (""Id"", ""Name"", ""Version"", ""CreatedBy"", ""RequiredCount"", ""OptionalCount"", ""CreatedAtUtc"")
                    VALUES (@templateId, 'Upgrade Template', 'v1', 'System administrator', 2, 0, @now);

                    INSERT INTO ""ClientTypes"" (""Id"", ""Name"", ""Description"", ""CreatedBy"", ""DefaultChecklistTemplateId"", ""CreatedAtUtc"")
                    VALUES (@clientTypeId, 'Upgrade Enterprise', 'Upgrade test type', 'System administrator', @templateId, @now);

                    INSERT INTO ""ChecklistItems"" (""Id"", ""ChecklistTemplateId"", ""DocumentName"", ""IsRequired"", ""OrderIndex"", ""CreatedBy"", ""CreatedAtUtc"")
                    VALUES
                        (@multiTemplateItemId, @templateId, 'Master Agreement', TRUE, 1, 'System administrator', @now),
                        (@legacyTemplateItemId, @templateId, 'Legacy NDA', TRUE, 2, 'System administrator', @now);

                    INSERT INTO ""Users"" (""Id"", ""FullName"", ""Email"", ""PasswordHash"", ""Role"", ""IsActive"", ""CreatedAtUtc"")
                    VALUES
                        (@managerId, 'Upgrade Manager', 'mgr@upg.local', 'hash', 'OnboardingManager', TRUE, @now),
                        (@r1Id, 'Legal Reviewer', 'r1@upg.local', 'hash', 'Reviewer', TRUE, @now),
                        (@r2Id, 'Finance Reviewer', 'r2@upg.local', 'hash', 'Reviewer', TRUE, @now),
                        (@r3Id, 'Final Reviewer', 'r3@upg.local', 'hash', 'Reviewer', TRUE, @now);

                    INSERT INTO ""ChecklistItemApprovalSteps"" (""Id"", ""ChecklistItemId"", ""SequenceOrder"", ""StepName"", ""ReviewerId"", ""DueInDays"", ""CreatedAtUtc"")
                    VALUES
                        (gen_random_uuid(), @multiTemplateItemId, 1, 'Legal review', @r1Id, 2, @now),
                        (gen_random_uuid(), @multiTemplateItemId, 2, 'Finance review', @r2Id, 3, @now),
                        (gen_random_uuid(), @multiTemplateItemId, 3, 'Final approval', @r3Id, 1, @now);

                    INSERT INTO ""OnboardingCases"" (""Id"", ""ReferenceCode"", ""ClientOrganisationId"", ""ClientTypeId"", ""OwnerUserId"", ""TargetCompletionDate"", ""Status"", ""CreatedBy"", ""CreatedAtUtc"")
                    VALUES (@caseId, 'UPG-001', @orgId, @clientTypeId, @managerId, @now, 'In review', 'Upgrade Manager', @now);

                    INSERT INTO ""OnboardingCaseItems"" (""Id"", ""OnboardingCaseId"", ""ChecklistItemId"", ""DocumentName"", ""IsRequired"", ""OrderIndex"", ""Status"", ""AssignedReviewerId"", ""ReviewerName"", ""CreatedAtUtc"")
                    VALUES
                        (@multiCaseItemId, @caseId, @multiTemplateItemId, 'Master Agreement', TRUE, 1, 'In review', @r1Id, 'Legal Reviewer', @now),
                        (@legacyCaseItemId, @caseId, @legacyTemplateItemId, 'Legacy NDA', TRUE, 2, 'In review', @r1Id, 'Legal Reviewer', @now);

                    INSERT INTO ""ApprovalSteps"" (""Id"", ""CaseChecklistItemId"", ""OnboardingCaseId"", ""DocumentId"", ""DocumentVersionId"", ""DocumentVersionNumber"", ""ReviewerId"", ""SequenceOrder"", ""TotalSteps"", ""StepName"", ""Status"", ""RowVersion"", ""CreatedAtUtc"", ""UpdatedAtUtc"")
                    VALUES
                        (@multiStep1Id, @multiCaseItemId, @caseId, @multiDocId, @multiVersionId, 1, @r1Id, 1, 3, 'Legal review', 'Pending', gen_random_uuid(), @now, @now),
                        (@legacyStep1Id, @legacyCaseItemId, @caseId, NULL, NULL, 1, @r1Id, 1, 1, '', 'Pending', gen_random_uuid(), @now, @now);
                ";
                cmd.Parameters.AddWithValue("orgId", orgId);
                cmd.Parameters.AddWithValue("templateId", templateId);
                cmd.Parameters.AddWithValue("clientTypeId", clientTypeId);
                cmd.Parameters.AddWithValue("multiTemplateItemId", multiTemplateItemId);
                cmd.Parameters.AddWithValue("legacyTemplateItemId", legacyTemplateItemId);
                cmd.Parameters.AddWithValue("managerId", managerId);
                cmd.Parameters.AddWithValue("r1Id", r1Id);
                cmd.Parameters.AddWithValue("r2Id", r2Id);
                cmd.Parameters.AddWithValue("r3Id", r3Id);
                cmd.Parameters.AddWithValue("caseId", caseId);
                cmd.Parameters.AddWithValue("multiCaseItemId", multiCaseItemId);
                cmd.Parameters.AddWithValue("legacyCaseItemId", legacyCaseItemId);
                cmd.Parameters.AddWithValue("multiDocId", multiDocId);
                cmd.Parameters.AddWithValue("multiVersionId", multiVersionId);
                cmd.Parameters.AddWithValue("multiStep1Id", multiStep1Id);
                cmd.Parameters.AddWithValue("legacyStep1Id", legacyStep1Id);
                cmd.Parameters.AddWithValue("now", now);
                await cmd.ExecuteNonQueryAsync();
            }

            // 3. Upgrade temp database to latest migration (runs AddApprovalWorkflowRunsAndSnapshots backfill).
            await using (var postDb = new AppDbContext(tempOptions))
            {
                await postDb.Database.MigrateAsync();
            }

            // 4. Edit live templates AFTER migration:
            //    - Shorten multi-step template from 3 steps down to 1 step and rename Step 1.
            //    - Add a brand-new 2-step template to the legacy single-step item.
            await using (var editDb = new AppDbContext(tempOptions))
            {
                await editDb.ChecklistItemApprovalSteps
                    .Where(s => s.ChecklistItemId == multiTemplateItemId && s.SequenceOrder > 1)
                    .ExecuteDeleteAsync();

                await editDb.ChecklistItemApprovalSteps
                    .Where(s => s.ChecklistItemId == multiTemplateItemId && s.SequenceOrder == 1)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.StepName, "Shortened single check"));

                editDb.ChecklistItemApprovalSteps.AddRange(
                    new ChecklistItemApprovalStep
                    {
                        Id = Guid.NewGuid(),
                        ChecklistItemId = legacyTemplateItemId,
                        SequenceOrder = 1,
                        StepName = "New Legal",
                        ReviewerId = r1Id,
                        DueInDays = 2
                    },
                    new ChecklistItemApprovalStep
                    {
                        Id = Guid.NewGuid(),
                        ChecklistItemId = legacyTemplateItemId,
                        SequenceOrder = 2,
                        StepName = "New Finance",
                        ReviewerId = r2Id,
                        DueInDays = 2
                    });
                await editDb.SaveChangesAsync();
            }

            // 5. Verify both migrated in-progress reviews remain pinned to their pre-migration workflow!
            await using (var verifyDb = new AppDbContext(tempOptions))
            {
                var multiStep = await verifyDb.ApprovalSteps.AsNoTracking().SingleAsync(s => s.Id == multiStep1Id);
                var legacyStep = await verifyDb.ApprovalSteps.AsNoTracking().SingleAsync(s => s.Id == legacyStep1Id);
                Assert.NotNull(multiStep.ApprovalWorkflowRunId);
                Assert.NotNull(legacyStep.ApprovalWorkflowRunId);

                var multiRunSteps = await verifyDb.ApprovalWorkflowRunSteps
                    .AsNoTracking()
                    .Where(rs => rs.ApprovalWorkflowRunId == multiStep.ApprovalWorkflowRunId)
                    .OrderBy(rs => rs.SequenceOrder)
                    .ToListAsync();
                Assert.Equal(3, multiRunSteps.Count);

                var legacyRunSteps = await verifyDb.ApprovalWorkflowRunSteps
                    .AsNoTracking()
                    .Where(rs => rs.ApprovalWorkflowRunId == legacyStep.ApprovalWorkflowRunId)
                    .ToListAsync();
                Assert.Single(legacyRunSteps);

                // Queue hints for pre-existing 3-step review still show Step 1 of 3 with NextStepName = "Finance review".
                var queueService = new ReviewerQueueService(verifyDb, timeProvider: clock);
                var multiDetail = await queueService.GetMyQueueItemDetailAsync(r1Id, multiStep1Id);
                Assert.Equal(ReviewTaskAccessOutcome.Found, multiDetail.Outcome);
                Assert.Equal(1, multiDetail.Task!.StepNumber);
                Assert.Equal(3, multiDetail.Task.TotalSteps);
                Assert.Equal("Legal review", multiDetail.Task.StepName);
                Assert.Equal("Finance review", multiDetail.Task.NextStepName);

                // Queue hints for pre-existing legacy 1-step review still show Step 1 of 1 with no next step.
                var legacyDetail = await queueService.GetMyQueueItemDetailAsync(r1Id, legacyStep1Id);
                Assert.Equal(ReviewTaskAccessOutcome.Found, legacyDetail.Outcome);
                Assert.Equal(1, legacyDetail.Task!.StepNumber);
                Assert.Equal(1, legacyDetail.Task.TotalSteps);
                Assert.Null(legacyDetail.Task.NextStepName);
            }

            // Approving migrated multi-step Step 1 must promote to Step 2 ("Finance review") -> Step 3 ("Final approval") -> finalize.
            Guid multiStep2Id;
            await using (var db = new AppDbContext(tempOptions))
            {
                var r1 = await new ApprovalService(db, clock).ApproveStepAsync(new ApproveStepCommand(
                    ApprovalStepId: multiStep1Id,
                    ReviewerUserId: r1Id,
                    ActorName: "Legal Reviewer",
                    ActorRole: AppRoles.Reviewer));
                Assert.Equal(ApproveStepOutcome.Approved, r1.Outcome);
                Assert.False(r1.Response!.IsFinalApproval);
                Assert.NotNull(r1.Response.NextStep);
                Assert.Equal(2, r1.Response.NextStep!.StepNumber);
                Assert.Equal(3, r1.Response.NextStep.TotalSteps);
                Assert.Equal("Finance review", r1.Response.NextStep.StepName);
                Assert.Equal(r2Id, r1.Response.NextStep.ReviewerId);
                multiStep2Id = r1.Response.NextStep.ApprovalStepId;
            }

            Guid multiStep3Id;
            await using (var db = new AppDbContext(tempOptions))
            {
                var r2 = await new ApprovalService(db, clock).ApproveStepAsync(new ApproveStepCommand(
                    ApprovalStepId: multiStep2Id,
                    ReviewerUserId: r2Id,
                    ActorName: "Finance Reviewer",
                    ActorRole: AppRoles.Reviewer));
                Assert.Equal(ApproveStepOutcome.Approved, r2.Outcome);
                Assert.False(r2.Response!.IsFinalApproval);
                Assert.NotNull(r2.Response.NextStep);
                Assert.Equal(3, r2.Response.NextStep!.StepNumber);
                Assert.Equal("Final approval", r2.Response.NextStep.StepName);
                Assert.Equal(r3Id, r2.Response.NextStep.ReviewerId);
                multiStep3Id = r2.Response.NextStep.ApprovalStepId;
            }

            await using (var db = new AppDbContext(tempOptions))
            {
                var r3 = await new ApprovalService(db, clock).ApproveStepAsync(new ApproveStepCommand(
                    ApprovalStepId: multiStep3Id,
                    ReviewerUserId: r3Id,
                    ActorName: "Final Reviewer",
                    ActorRole: AppRoles.Reviewer));
                Assert.Equal(ApproveStepOutcome.Approved, r3.Outcome);
                Assert.True(r3.Response!.IsFinalApproval);
                Assert.Equal(OnboardingItemStatuses.Approved, r3.Response.ItemStatus);
            }

            // Approving migrated legacy 1-step review must finalize immediately despite the post-migration 2-step template!
            await using (var db = new AppDbContext(tempOptions))
            {
                var leg = await new ApprovalService(db, clock).ApproveStepAsync(new ApproveStepCommand(
                    ApprovalStepId: legacyStep1Id,
                    ReviewerUserId: r1Id,
                    ActorName: "Legal Reviewer",
                    ActorRole: AppRoles.Reviewer));
                Assert.Equal(ApproveStepOutcome.Approved, leg.Outcome);
                Assert.True(leg.Response!.IsFinalApproval);
                Assert.Equal(OnboardingItemStatuses.Approved, leg.Response.ItemStatus);
                Assert.True(leg.Response.CaseCompleted);
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var adminConn = new NpgsqlConnection(adminBuilder.ConnectionString);
            await adminConn.OpenAsync();
            await using var terminateCmd = adminConn.CreateCommand();
            terminateCmd.CommandText = @"
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = @dbName AND pid <> pg_backend_pid();";
            terminateCmd.Parameters.AddWithValue("dbName", tempDbName);
            await terminateCmd.ExecuteNonQueryAsync();

            await using var dropCmd = adminConn.CreateCommand();
            dropCmd.CommandText = $@"DROP DATABASE IF EXISTS ""{tempDbName}""";
            await dropCmd.ExecuteNonQueryAsync();
        }
    }
}
