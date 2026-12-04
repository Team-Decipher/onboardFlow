using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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

public class ReviewerReassignmentTests
{
    private sealed class StubApprovalService : IApprovalService
    {
        public Task<ApproveStepResult> ApproveStepAsync(
            ApproveStepCommand command,
            System.Threading.CancellationToken ct = default)
            => throw new NotImplementedException();
    }

    private static (AppDbContext db, ApprovalStepsController controller) CreateControllerWithDb(
        string actorRole = AppRoles.OnboardingManager,
        string actorName = "Maya Chen",
        string actorEmail = "maya.chen@onboardflow.com")
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);

        var repo = new ApprovalReassignmentRepository(db);
        var reassignmentService = new ApprovalReassignmentService(repo);
        var controller = new ApprovalStepsController(new StubApprovalService(), reassignmentService);

        var actorId = Guid.NewGuid().ToString();
        var claims = new List<Claim>
        {
            new("userId", actorId),
            new(ClaimTypes.NameIdentifier, actorId),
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

        return (db, controller);
    }

    private static async Task<(OnboardingCase onboardingCase, OnboardingCaseItem item, ApprovalStep step, User oldReviewer, User newReviewer, User inactiveReviewer, User manager)>
        SeedScenarioAsync(AppDbContext db, ApprovalStepStatus stepStatus = ApprovalStepStatus.Pending)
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
        var oldReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Rowan Ellis",
            Email = "rowan.ellis@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };
        var newReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Amara Silva",
            Email = "amara.silva@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };
        var inactiveReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Inactive Reviewer",
            Email = "inactive@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = false
        };

        db.ClientOrganisations.Add(org);
        db.ClientTypes.Add(clientType);
        db.Users.AddRange(owner, oldReviewer, newReviewer, inactiveReviewer);

        var onboardingCase = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2026-0142",
            ClientOrganisationId = org.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = owner.Id,
            TargetCompletionDate = DateTime.UtcNow.AddDays(10),
            Status = "In review"
        };
        db.OnboardingCases.Add(onboardingCase);

        var item = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            DocumentName = "Ownership declaration",
            IsRequired = true,
            OrderIndex = 1,
            Status = OnboardingItemStatuses.InReview,
            AssignedReviewerId = oldReviewer.Id,
            ReviewerName = oldReviewer.FullName,
            DueDate = DateTime.UtcNow.AddDays(3)
        };
        db.OnboardingCaseItems.Add(item);

        var step = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            CaseChecklistItemId = item.Id,
            ReviewerId = oldReviewer.Id,
            SequenceOrder = 1,
            Status = stepStatus,
            DueDate = item.DueDate
        };
        db.ApprovalSteps.Add(step);

        await db.SaveChangesAsync();
        return (onboardingCase, item, step, oldReviewer, newReviewer, inactiveReviewer, owner);
    }

    [Fact]
    public void ReassignAndReviewersEndpoints_AllowOnlyAdministratorAndOnboardingManager()
    {
        foreach (var methodName in new[] { nameof(ApprovalStepsController.ReassignReviewer), nameof(ApprovalStepsController.GetActiveReviewers) })
        {
            var method = typeof(ApprovalStepsController).GetMethod(methodName);
            Assert.NotNull(method);

            var authAttr = method.GetCustomAttribute<AuthorizeAttribute>();
            Assert.NotNull(authAttr);
            Assert.NotNull(authAttr.Roles);

            var roles = authAttr.Roles.Split(',').Select(r => r.Trim()).ToList();
            Assert.Equal(2, roles.Count);
            Assert.Contains(AppRoles.Administrator, roles);
            Assert.Contains(AppRoles.OnboardingManager, roles);
            Assert.DoesNotContain(AppRoles.Reviewer, roles);
            Assert.DoesNotContain(AppRoles.Client, roles);
        }
    }

    [Theory]
    [InlineData(ApprovalStepStatus.Approved)]
    [InlineData(ApprovalStepStatus.Rejected)]
    [InlineData(ApprovalStepStatus.Skipped)]
    [InlineData(ApprovalStepStatus.Reassigned)]
    public async Task ReassignReviewer_RejectsNonPendingSteps_WithConflict(ApprovalStepStatus nonPendingStatus)
    {
        var (db, controller) = CreateControllerWithDb();
        var (_, _, step, _, newReviewer, _, _) = await SeedScenarioAsync(db, nonPendingStatus);

        var result = await controller.ReassignReviewer(step.Id, new ReassignReviewerRequestDto { NewReviewerId = newReviewer.Id });

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task ReassignReviewer_RejectsInactiveOrNonReviewerUsers_WithBadRequest()
    {
        var (db, controller) = CreateControllerWithDb();
        var (_, _, step, _, _, inactiveReviewer, manager) = await SeedScenarioAsync(db, ApprovalStepStatus.Pending);

        var inactiveResult = await controller.ReassignReviewer(step.Id, new ReassignReviewerRequestDto { NewReviewerId = inactiveReviewer.Id });
        var inactiveBadRequest = Assert.IsType<BadRequestObjectResult>(inactiveResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, inactiveBadRequest.StatusCode);

        var nonReviewerResult = await controller.ReassignReviewer(step.Id, new ReassignReviewerRequestDto { NewReviewerId = manager.Id });
        var nonReviewerBadRequest = Assert.IsType<BadRequestObjectResult>(nonReviewerResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, nonReviewerBadRequest.StatusCode);
    }

    [Fact]
    public async Task ReassignReviewer_SwapsQueueAssignment_AndPersistsAuditEntry()
    {
        var (db, controller) = CreateControllerWithDb(AppRoles.OnboardingManager, "Maya Chen", "maya.chen@onboardflow.com");
        var (onboardingCase, item, step, oldReviewer, newReviewer, _, _) = await SeedScenarioAsync(db, ApprovalStepStatus.Pending);

        var result = await controller.ReassignReviewer(step.Id, new ReassignReviewerRequestDto { NewReviewerId = newReviewer.Id });

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<ReassignReviewerResponseDto>(okResult.Value);
        Assert.Equal(oldReviewer.Id, response.PreviousReviewerId);
        Assert.Equal(newReviewer.Id, response.NewReviewerId);
        Assert.Equal("Pending", response.Status);

        var updatedStep = await db.ApprovalSteps.AsNoTracking().FirstAsync(s => s.Id == step.Id);
        Assert.Equal(newReviewer.Id, updatedStep.ReviewerId);

        var updatedItem = await db.OnboardingCaseItems.AsNoTracking().FirstAsync(i => i.Id == item.Id);
        Assert.Equal(newReviewer.Id, updatedItem.AssignedReviewerId);
        Assert.Equal(newReviewer.FullName, updatedItem.ReviewerName);

        // Previous reviewer no longer sees the pending step; newly assigned reviewer does
        var queueService = new ReviewerQueueService(db);
        var oldReviewerQueue = await queueService.GetMyQueueAsync(oldReviewer.Id, new ReviewerQueueQuery());
        var newReviewerQueue = await queueService.GetMyQueueAsync(newReviewer.Id, new ReviewerQueueQuery());
        Assert.Empty(oldReviewerQueue.Items);
        Assert.Single(newReviewerQueue.Items);
        Assert.Equal(step.Id, newReviewerQueue.Items[0].ApprovalStepId);

        // Audit record persisted with old reviewer, new reviewer, actor, and timestamp
        var audit = await db.AuditLogs.AsNoTracking().FirstOrDefaultAsync(a => a.Action == "REVIEWER_REASSIGNED");
        Assert.NotNull(audit);
        Assert.Equal(onboardingCase.Id, audit.RelatedCaseId);
        Assert.Equal("Maya Chen", audit.ActorName);
        Assert.Contains(oldReviewer.FullName, audit.Details);
        Assert.Contains(newReviewer.FullName, audit.Details);
    }

    [Fact]
    public async Task ReassignReviewer_AllowsOverduePendingStep()
    {
        var (db, controller) = CreateControllerWithDb(AppRoles.Administrator, "Admin User", "admin@onboardflow.com");
        var (_, item, step, _, newReviewer, _, _) = await SeedScenarioAsync(db, ApprovalStepStatus.Pending);

        step.DueDate = DateTime.UtcNow.AddDays(-5);
        item.DueDate = DateTime.UtcNow.AddDays(-5);
        await db.SaveChangesAsync();

        var result = await controller.ReassignReviewer(step.Id, new ReassignReviewerRequestDto { NewReviewerId = newReviewer.Id });

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<ReassignReviewerResponseDto>(okResult.Value);
        Assert.Equal(newReviewer.Id, response.NewReviewerId);
    }

    [Fact]
    public async Task ReassignReviewer_RejectsWhenLinkedChecklistItemIsFinalized_WithConflict()
    {
        var (db, controller) = CreateControllerWithDb();
        var (_, item, step, _, newReviewer, _, _) = await SeedScenarioAsync(db, ApprovalStepStatus.Pending);

        item.Status = OnboardingItemStatuses.Approved;
        await db.SaveChangesAsync();

        var result = await controller.ReassignReviewer(step.Id, new ReassignReviewerRequestDto { NewReviewerId = newReviewer.Id });

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task ReassignReviewer_ReturnsUnauthorized_WhenUserIdClaimIsMissing()
    {
        var (db, controller) = CreateControllerWithDb();
        var (_, _, step, _, newReviewer, _, _) = await SeedScenarioAsync(db, ApprovalStepStatus.Pending);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.Role, AppRoles.OnboardingManager)
                }, "TestAuth"))
            }
        };

        var result = await controller.ReassignReviewer(step.Id, new ReassignReviewerRequestDto { NewReviewerId = newReviewer.Id });

        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status401Unauthorized, unauthorized.StatusCode);
    }
}
