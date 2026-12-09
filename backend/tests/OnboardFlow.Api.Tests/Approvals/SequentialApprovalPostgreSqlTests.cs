using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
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
}
