using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Controllers;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Repositories;
using OnboardFlow.Api.Modules.Approvals.Services;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests.Approvals;

public class ApprovalStepDueDateTests
{
    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider(DateTimeOffset nowUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => nowUtc;
    }

    private sealed class StubApprovalService : IApprovalService
    {
        public Task<ApproveStepResult> ApproveStepAsync(
            ApproveStepCommand command,
            CancellationToken ct = default)
            => throw new NotImplementedException();
    }

    private static (AppDbContext db, ApprovalStepsController controller, Guid actorId) CreateControllerWithDb(
        string actorRole = AppRoles.OnboardingManager,
        string actorName = "Maya Chen",
        string actorEmail = "maya.chen@onboardflow.com",
        TimeProvider? timeProvider = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);

        var repo = new ApprovalDueDateRepository(db);
        var dueDateService = new ApprovalDueDateService(repo, timeProvider ?? new FixedTimeProvider(FixedNowUtc));
        var controller = new ApprovalStepsController(
            new StubApprovalService(),
            reassignmentService: null,
            dueDateService: dueDateService);

        var actorId = Guid.NewGuid();
        var claims = new List<Claim>
        {
            new("userId", actorId.ToString()),
            new(ClaimTypes.NameIdentifier, actorId.ToString()),
            new(ClaimTypes.Name, actorName),
            new(ClaimTypes.Email, actorEmail),
            new(ClaimTypes.Role, actorRole),
            new("role", actorRole)
        };

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"))
            }
        };

        return (db, controller, actorId);
    }

    private static async Task<(OnboardingCase onboardingCase, OnboardingCaseItem item, ApprovalStep step, User reviewer)>
        SeedScenarioAsync(
            AppDbContext db,
            ApprovalStepStatus stepStatus = ApprovalStepStatus.Pending,
            string itemStatus = OnboardingItemStatuses.InReview,
            DateTime? itemDueDate = null,
            DateTime? stepDueDate = null,
            string stepName = "Compliance Review")
    {
        var org = new ClientOrganisation { Id = Guid.NewGuid(), Name = "Aurelia Manufacturing Ltd" };
        var clientType = new ClientType { Id = Guid.NewGuid(), Name = "Enterprise" };
        var owner = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Maya Chen",
            Email = "maya.chen@onboardflow.com",
            Role = AppRoles.OnboardingManager,
            IsActive = true
        };
        var reviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Rowan Ellis",
            Email = "rowan.ellis@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        db.ClientOrganisations.Add(org);
        db.ClientTypes.Add(clientType);
        db.Users.AddRange(owner, reviewer);

        var onboardingCase = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2026-0142",
            ClientOrganisationId = org.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = owner.Id,
            TargetCompletionDate = FixedNowUtc.UtcDateTime.Date.AddDays(14),
            Status = "In review"
        };
        db.OnboardingCases.Add(onboardingCase);

        var resolvedItemDue = itemDueDate ?? DateTime.SpecifyKind(FixedNowUtc.UtcDateTime.Date.AddDays(3), DateTimeKind.Utc);
        var resolvedStepDue = stepDueDate ?? resolvedItemDue;

        var item = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            DocumentName = "Ownership declaration",
            IsRequired = true,
            OrderIndex = 1,
            Status = itemStatus,
            AssignedReviewerId = reviewer.Id,
            ReviewerName = reviewer.FullName,
            DueDate = resolvedItemDue
        };
        db.OnboardingCaseItems.Add(item);

        var step = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            CaseChecklistItemId = item.Id,
            ReviewerId = reviewer.Id,
            SequenceOrder = 1,
            StepName = stepName,
            Status = stepStatus,
            DueDate = resolvedStepDue
        };
        db.ApprovalSteps.Add(step);

        await db.SaveChangesAsync();
        return (onboardingCase, item, step, reviewer);
    }

    [Fact]
    public void SetStepDueDateEndpoint_AllowsOnlyAdministratorAndOnboardingManager()
    {
        var method = typeof(ApprovalStepsController).GetMethod(nameof(ApprovalStepsController.SetStepDueDate));
        Assert.NotNull(method);

        var httpPut = method!.GetCustomAttribute<HttpPutAttribute>();
        Assert.NotNull(httpPut);
        Assert.Equal("api/approval-steps/{stepId:guid}/due-date", httpPut!.Template);

        var authorize = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);
        Assert.Equal($"{AppRoles.Administrator},{AppRoles.OnboardingManager}", authorize!.Roles);

        var roles = authorize.Roles!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Contains(AppRoles.Administrator, roles);
        Assert.Contains(AppRoles.OnboardingManager, roles);
        Assert.DoesNotContain(AppRoles.Reviewer, roles);
        Assert.DoesNotContain(AppRoles.Client, roles);
    }

    [Fact]
    public async Task SetStepDueDate_AsAdministrator_UpdatesDueDateAndReturnsPrevious()
    {
        var (db, controller, actorId) = CreateControllerWithDb(
            actorRole: AppRoles.Administrator,
            actorName: "Admin User",
            actorEmail: "admin@onboardflow.com");
        var (_, item, step, _) = await SeedScenarioAsync(db);
        var originalDueDate = step.DueDate;
        var targetDate = FixedNowUtc.UtcDateTime.Date.AddDays(10);

        var result = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = targetDate });

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<SetApprovalStepDueDateResponseDto>(ok.Value);
        Assert.Equal(step.Id, response.ApprovalStepId);
        Assert.Equal(step.OnboardingCaseId, response.OnboardingCaseId);
        Assert.Equal(item.Id, response.CaseChecklistItemId);
        Assert.Equal(originalDueDate, response.PreviousDueDate);
        Assert.Equal(DateTime.SpecifyKind(targetDate, DateTimeKind.Utc), response.DueDate);
        Assert.Equal(DateTimeKind.Utc, response.DueDate.Kind);

        var persistedStep = await db.ApprovalSteps.FindAsync(step.Id);
        Assert.NotNull(persistedStep);
        Assert.Equal(DateTime.SpecifyKind(targetDate, DateTimeKind.Utc), persistedStep!.DueDate);
        Assert.Equal(FixedNowUtc.UtcDateTime, persistedStep.UpdatedAtUtc);

        var audit = await db.AuditLogs.SingleAsync();
        Assert.Equal("APPROVAL_DUE_DATE_CHANGED", audit.Action);
        Assert.Equal(actorId.ToString(), audit.ActorId);
        Assert.Equal("Admin User", audit.ActorName);
        Assert.Equal("admin@onboardflow.com", audit.ActorEmail);
        Assert.Equal(AppRoles.Administrator, audit.ActorRole);
        Assert.Equal("ApprovalStep", audit.TargetEntity);
        Assert.Equal(step.Id.ToString(), audit.TargetId);
        Assert.Equal(step.OnboardingCaseId, audit.RelatedCaseId);
        Assert.Contains("Ownership declaration", audit.Details);
        Assert.Contains("Compliance Review", audit.Details);
        Assert.Contains("23 Dec 2026", audit.Details);
        Assert.Contains("30 Dec 2026", audit.Details);
    }

    [Fact]
    public async Task SetStepDueDate_AsOnboardingManager_UpdatesDueDateAndLeavesChecklistItemUnchanged()
    {
        var (db, controller, _) = CreateControllerWithDb(actorRole: AppRoles.OnboardingManager);
        var originalItemDue = DateTime.SpecifyKind(FixedNowUtc.UtcDateTime.Date.AddDays(3), DateTimeKind.Utc);
        var (_, item, step, _) = await SeedScenarioAsync(db, itemDueDate: originalItemDue, stepDueDate: originalItemDue);
        var newDue = FixedNowUtc.UtcDateTime.Date.AddDays(7);

        var result = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = newDue });

        Assert.IsType<OkObjectResult>(result.Result);

        var persistedItem = await db.OnboardingCaseItems.FindAsync(item.Id);
        Assert.NotNull(persistedItem);
        Assert.Equal(originalItemDue, persistedItem!.DueDate);
    }

    [Fact]
    public async Task SetStepDueDate_TodayIsAccepted_YesterdayIsRejected()
    {
        var (db, controller, _) = CreateControllerWithDb(timeProvider: new FixedTimeProvider(FixedNowUtc));
        var (_, _, step, _) = await SeedScenarioAsync(db);
        var originalDue = step.DueDate;
        var yesterday = FixedNowUtc.UtcDateTime.Date.AddDays(-1);

        var badResult = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = yesterday });

        Assert.IsType<BadRequestObjectResult>(badResult.Result);
        Assert.Equal(originalDue, (await db.ApprovalSteps.FindAsync(step.Id))!.DueDate);
        Assert.Empty(await db.AuditLogs.ToListAsync());

        var today = FixedNowUtc.UtcDateTime.Date;
        var okResult = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = today });

        var ok = Assert.IsType<OkObjectResult>(okResult.Result);
        var response = Assert.IsType<SetApprovalStepDueDateResponseDto>(ok.Value);
        Assert.Equal(DateTime.SpecifyKind(today, DateTimeKind.Utc), response.DueDate);
    }

    [Fact]
    public async Task SetStepDueDate_MissingOrDefaultDate_ReturnsBadRequest()
    {
        var (db, controller, _) = CreateControllerWithDb();
        var (_, _, step, _) = await SeedScenarioAsync(db);

        var nullResult = await controller.SetStepDueDate(step.Id, null);
        Assert.IsType<BadRequestObjectResult>(nullResult.Result);

        var defaultResult = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = default });
        Assert.IsType<BadRequestObjectResult>(defaultResult.Result);

        Assert.Empty(await db.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task SetStepDueDate_SameDateAsCurrent_ReturnsBadRequestAndWritesNoAudit()
    {
        var currentDue = DateTime.SpecifyKind(FixedNowUtc.UtcDateTime.Date.AddDays(5), DateTimeKind.Utc);
        var (db, controller, _) = CreateControllerWithDb();
        var (_, _, step, _) = await SeedScenarioAsync(db, itemDueDate: currentDue, stepDueDate: currentDue);

        var result = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = currentDue });

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(await db.AuditLogs.ToListAsync());
    }

    [Theory]
    [InlineData(ApprovalStepStatus.Approved)]
    [InlineData(ApprovalStepStatus.Rejected)]
    public async Task SetStepDueDate_WhenStepIsFinalized_ReturnsConflict(ApprovalStepStatus status)
    {
        var (db, controller, _) = CreateControllerWithDb();
        var (_, _, step, _) = await SeedScenarioAsync(db, stepStatus: status);

        var result = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(6) });

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Empty(await db.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task SetStepDueDate_WhenChecklistItemIsFinalized_ReturnsConflict()
    {
        var (db, controller, _) = CreateControllerWithDb();
        var (_, _, step, _) = await SeedScenarioAsync(
            db,
            stepStatus: ApprovalStepStatus.Pending,
            itemStatus: OnboardingItemStatuses.Approved);

        var result = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(6) });

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Empty(await db.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task SetStepDueDate_WhenStepDoesNotExist_ReturnsNotFound()
    {
        var (_, controller, _) = CreateControllerWithDb();

        var result = await controller.SetStepDueDate(
            Guid.NewGuid(),
            new SetApprovalStepDueDateRequestDto { DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(6) });

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [Fact]
    public async Task SetStepDueDate_WhenPreviousDueDateIsNull_AuditDetailsUseNone()
    {
        var (db, controller, _) = CreateControllerWithDb();
        var (_, item, step, _) = await SeedScenarioAsync(db);
        step.DueDate = null;
        item.DueDate = null;
        await db.SaveChangesAsync();

        var newDue = FixedNowUtc.UtcDateTime.Date.AddDays(4);
        var result = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = newDue });

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<SetApprovalStepDueDateResponseDto>(ok.Value);
        Assert.Null(response.PreviousDueDate);

        var audit = await db.AuditLogs.SingleAsync();
        Assert.Contains("from none to 24 Dec 2026.", audit.Details);
    }

    [Fact]
    public async Task ReviewerQueueService_ReflectsUpdatedStepDueDateAndOverdueState()
    {
        var (db, controller, _) = CreateControllerWithDb(timeProvider: new FixedTimeProvider(FixedNowUtc));
        var pastItemDue = DateTime.SpecifyKind(FixedNowUtc.UtcDateTime.Date.AddDays(-2), DateTimeKind.Utc);
        var (_, _, step, reviewer) = await SeedScenarioAsync(
            db,
            itemDueDate: pastItemDue,
            stepDueDate: pastItemDue);

        var queueService = new ReviewerQueueService(db, documentReader: null, timeProvider: new FixedTimeProvider(FixedNowUtc));

        var beforeQueue = await queueService.GetMyQueueAsync(reviewer.Id, new ReviewerQueueQuery());
        var beforeItem = Assert.Single(beforeQueue.Items);
        Assert.Equal(pastItemDue, beforeItem.DueDate);
        Assert.True(beforeItem.IsOverdue);

        var futureDue = DateTime.SpecifyKind(FixedNowUtc.UtcDateTime.Date.AddDays(5), DateTimeKind.Utc);
        var updateResult = await controller.SetStepDueDate(
            step.Id,
            new SetApprovalStepDueDateRequestDto { DueDate = futureDue });
        Assert.IsType<OkObjectResult>(updateResult.Result);

        var afterQueue = await queueService.GetMyQueueAsync(reviewer.Id, new ReviewerQueueQuery());
        var afterItem = Assert.Single(afterQueue.Items);
        Assert.Equal(futureDue, afterItem.DueDate);
        Assert.False(afterItem.IsOverdue);
    }
}

[Collection("PostgreSqlSequentialApprovals")]
public sealed class ApprovalStepDueDatePostgreSqlTests : IAsyncLifetime
{
    private static readonly SemaphoreSlim MigrationLock = new(1, 1);
    private static bool _migrated;

    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);

    private readonly string? _connectionString;
    private readonly List<Guid> _createdCaseIds = new();
    private readonly List<Guid> _createdOrgIds = new();
    private readonly List<Guid> _createdClientTypeIds = new();
    private readonly List<Guid> _createdUserIds = new();

    public ApprovalStepDueDatePostgreSqlTests()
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

    private sealed class StaleRowVersionRepositoryDecorator : IApprovalDueDateRepository
    {
        private readonly IApprovalDueDateRepository _inner;
        private readonly Guid _staleRowVersion;

        public StaleRowVersionRepositoryDecorator(IApprovalDueDateRepository inner, Guid staleRowVersion)
        {
            _inner = inner;
            _staleRowVersion = staleRowVersion;
        }

        public bool IsRelationalDatabase => _inner.IsRelationalDatabase;

        public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default)
            => _inner.BeginTransactionAsync(ct);

        public async Task<ApprovalStep?> GetApprovalStepWithDetailsAsync(Guid approvalStepId, CancellationToken ct = default)
        {
            var step = await _inner.GetApprovalStepWithDetailsAsync(approvalStepId, ct);
            if (step is not null)
            {
                step.RowVersion = _staleRowVersion;
            }
            return step;
        }

        public Task<bool> TryConditionalUpdateDueDateAsync(
            Guid approvalStepId,
            Guid expectedRowVersion,
            DateTime newDueDateUtc,
            DateTime utcNow,
            CancellationToken ct = default)
            => _inner.TryConditionalUpdateDueDateAsync(approvalStepId, expectedRowVersion, newDueDateUtc, utcNow, ct);

        public Task AddAuditEntryAsync(AuditEntry entry, CancellationToken ct = default)
            => _inner.AddAuditEntryAsync(entry, ct);

        public Task SaveChangesAsync(CancellationToken ct = default)
            => _inner.SaveChangesAsync(ct);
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

        try
        {
            await using var db = CreateDbContext();
            if (_createdCaseIds.Count > 0)
            {
                await db.AuditLogs.Where(a => a.RelatedCaseId != null && _createdCaseIds.Contains(a.RelatedCaseId.Value)).ExecuteDeleteAsync();
                await db.ApprovalSteps.Where(s => _createdCaseIds.Contains(s.OnboardingCaseId)).ExecuteDeleteAsync();
                await db.OnboardingCaseItems.Where(i => _createdCaseIds.Contains(i.OnboardingCaseId)).ExecuteDeleteAsync();
                await db.OnboardingCases.Where(c => _createdCaseIds.Contains(c.Id)).ExecuteDeleteAsync();
            }
            if (_createdUserIds.Count > 0)
            {
                await db.Users.Where(u => _createdUserIds.Contains(u.Id)).ExecuteDeleteAsync();
            }
            if (_createdOrgIds.Count > 0)
            {
                await db.ClientOrganisations.Where(o => _createdOrgIds.Contains(o.Id)).ExecuteDeleteAsync();
            }
            if (_createdClientTypeIds.Count > 0)
            {
                await db.ClientTypes.Where(t => _createdClientTypeIds.Contains(t.Id)).ExecuteDeleteAsync();
            }
        }
        catch
        {
            // Best-effort cleanup for integration test rows.
        }
    }

    [PostgresFact]
    public async Task SetDueDateAsync_OnPostgreSql_UpdatesRowVersionAndRejectsStaleRowVersionWithConflict()
    {
        await using var seedDb = CreateDbContext();
        var org = new ClientOrganisation { Id = Guid.NewGuid(), Name = "PG Due Date Org" };
        var clientType = new ClientType { Id = Guid.NewGuid(), Name = $"PG Type {Guid.NewGuid():N}" };
        var owner = new User
        {
            Id = Guid.NewGuid(),
            FullName = "PG Manager",
            Email = $"pg-mgr-{Guid.NewGuid():N}@onboardflow.test",
            Role = AppRoles.OnboardingManager,
            IsActive = true
        };
        var reviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "PG Reviewer",
            Email = $"pg-rev-{Guid.NewGuid():N}@onboardflow.test",
            Role = AppRoles.Reviewer,
            IsActive = true
        };
        var onboardingCase = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = $"CASE-PG-{Guid.NewGuid():N}"[..16],
            ClientOrganisationId = org.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = owner.Id,
            TargetCompletionDate = DateTime.SpecifyKind(FixedNowUtc.UtcDateTime.Date.AddDays(14), DateTimeKind.Utc),
            Status = "In review"
        };
        var item = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            DocumentName = "PG Ownership Form",
            IsRequired = true,
            OrderIndex = 1,
            Status = OnboardingItemStatuses.InReview,
            AssignedReviewerId = reviewer.Id,
            ReviewerName = reviewer.FullName,
            DueDate = DateTime.SpecifyKind(FixedNowUtc.UtcDateTime.Date.AddDays(3), DateTimeKind.Utc)
        };
        var initialRowVersion = Guid.NewGuid();
        var step = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            CaseChecklistItemId = item.Id,
            ReviewerId = reviewer.Id,
            SequenceOrder = 1,
            StepName = "Legal Review",
            Status = ApprovalStepStatus.Pending,
            DueDate = item.DueDate,
            RowVersion = initialRowVersion
        };

        _createdOrgIds.Add(org.Id);
        _createdClientTypeIds.Add(clientType.Id);
        _createdUserIds.AddRange(new[] { owner.Id, reviewer.Id });
        _createdCaseIds.Add(onboardingCase.Id);

        seedDb.ClientOrganisations.Add(org);
        seedDb.ClientTypes.Add(clientType);
        seedDb.Users.AddRange(owner, reviewer);
        seedDb.OnboardingCases.Add(onboardingCase);
        seedDb.OnboardingCaseItems.Add(item);
        seedDb.ApprovalSteps.Add(step);
        await seedDb.SaveChangesAsync();

        await using var conflictDb = CreateDbContext();
        var staleService = new ApprovalDueDateService(
            new StaleRowVersionRepositoryDecorator(new ApprovalDueDateRepository(conflictDb), Guid.NewGuid()),
            new FixedTimeProvider(FixedNowUtc));

        var conflictResult = await staleService.SetDueDateAsync(new SetApprovalStepDueDateCommand(
            step.Id,
            FixedNowUtc.UtcDateTime.Date.AddDays(8),
            owner.Id,
            owner.FullName,
            owner.Email,
            owner.Role));

        Assert.Equal(SetApprovalStepDueDateOutcome.Conflict, conflictResult.Outcome);

        await using var updateDb = CreateDbContext();
        var service = new ApprovalDueDateService(
            new ApprovalDueDateRepository(updateDb),
            new FixedTimeProvider(FixedNowUtc));

        var okResult = await service.SetDueDateAsync(new SetApprovalStepDueDateCommand(
            step.Id,
            FixedNowUtc.UtcDateTime.Date.AddDays(8),
            owner.Id,
            owner.FullName,
            owner.Email,
            owner.Role));

        Assert.Equal(SetApprovalStepDueDateOutcome.Succeeded, okResult.Outcome);

        await using var verifyDb = CreateDbContext();
        var persisted = await verifyDb.ApprovalSteps.AsNoTracking().SingleAsync(s => s.Id == step.Id);
        Assert.NotEqual(initialRowVersion, persisted.RowVersion);
        Assert.Equal(DateTime.SpecifyKind(FixedNowUtc.UtcDateTime.Date.AddDays(8), DateTimeKind.Utc), persisted.DueDate);
        Assert.Equal(1, await verifyDb.AuditLogs.CountAsync(a => a.RelatedCaseId == onboardingCase.Id));
    }
}
