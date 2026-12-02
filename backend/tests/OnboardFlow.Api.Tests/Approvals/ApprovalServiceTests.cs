using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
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
using OnboardFlow.Api.Modules.Approvals.Services;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests.Approvals;

public class ApprovalServiceTests
{
    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 12, 2, 6, 30, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private static AppDbContext CreateAppDb(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static ClaimsPrincipal CreatePrincipal(Guid userId, string fullName, string email, string role)
    {
        var claims = new List<Claim>
        {
            new("userId", userId.ToString()),
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new("sub", userId.ToString()),
            new(ClaimTypes.Name, fullName),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Role, role)
        };

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private static ApprovalStepsController CreateController(
        AppDbContext db,
        User? actingUser,
        TimeProvider? timeProvider = null)
    {
        var service = new ApprovalService(db, timeProvider ?? new FixedTimeProvider(FixedNowUtc));
        var controller = new ApprovalStepsController(service);

        if (actingUser is not null)
        {
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = CreatePrincipal(actingUser.Id, actingUser.FullName, actingUser.Email, actingUser.Role)
                }
            };
        }
        else
        {
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            };
        }

        return controller;
    }

    private static async Task<(User ReviewerA, User ReviewerB, OnboardingCaseItem Item, ApprovalStep Step1)> SeedSingleStepAsync(
        AppDbContext db)
    {
        var reviewerA = new User
        {
            Id = Guid.NewGuid(),
            Email = "reviewer.a@onboardflow.local",
            FullName = "Reviewer A",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var reviewerB = new User
        {
            Id = Guid.NewGuid(),
            Email = "reviewer.b@onboardflow.local",
            FullName = "Reviewer B",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var org = new ClientOrganisation
        {
            Id = Guid.NewGuid(),
            Name = "Acme Corp",
            Category = "Enterprise"
        };

        var clientType = new ClientType
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise"
        };

        var onboardingCase = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2801",
            ClientOrganisationId = org.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = reviewerA.Id,
            Status = "In progress"
        };

        var item = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            DocumentName = "Certificate of Incorporation",
            IsRequired = true,
            OrderIndex = 1,
            Status = OnboardingItemStatuses.InReview,
            AssignedReviewerId = reviewerA.Id,
            ReviewerName = reviewerA.FullName
        };

        var step = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            CaseChecklistItemId = item.Id,
            OnboardingCaseId = onboardingCase.Id,
            DocumentId = Guid.NewGuid(),
            DocumentVersionId = Guid.NewGuid(),
            DocumentVersionNumber = 1,
            ReviewerId = reviewerA.Id,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Pending
        };

        db.Users.AddRange(reviewerA, reviewerB);
        db.ClientOrganisations.Add(org);
        db.ClientTypes.Add(clientType);
        db.OnboardingCases.Add(onboardingCase);
        db.OnboardingCaseItems.Add(item);
        db.ApprovalSteps.Add(step);
        await db.SaveChangesAsync();

        return (reviewerA, reviewerB, item, step);
    }

    [Fact]
    public async Task Test1_ApproveStep_CorrectReviewer_ApprovesStepAndCompletesChecklistItem()
    {
        await using var db = CreateAppDb();
        var (reviewerA, _, item, step) = await SeedSingleStepAsync(db);
        var controller = CreateController(db, reviewerA);

        var actionResult = await controller.ApproveStep(
            step.Id,
            new ApproveStepRequestDto { Comment = "Looks valid." });

        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var payload = Assert.IsType<ApproveStepResponseDto>(okResult.Value);

        Assert.Equal(step.Id, payload.ApprovalStepId);
        Assert.Equal(nameof(ApprovalStepStatus.Approved), payload.StepStatus);
        Assert.Equal(OnboardingItemStatuses.Approved, payload.ChecklistItemStatus);
        Assert.Equal(reviewerA.Id, payload.ApprovedByUserId);
        Assert.Equal(FixedNowUtc.UtcDateTime, payload.ApprovedAtUtc);
        Assert.Equal("Document approved successfully!", payload.Message);

        var savedStep = await db.ApprovalSteps.SingleAsync(s => s.Id == step.Id);
        Assert.Equal(ApprovalStepStatus.Approved, savedStep.Status);
        Assert.Equal(reviewerA.Id, savedStep.ApprovedByUserId);
        Assert.Equal(FixedNowUtc.UtcDateTime, savedStep.ReviewedAtUtc);
        Assert.Equal("Looks valid.", savedStep.DecisionComment);

        var savedItem = await db.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.Approved, savedItem.Status);

        var audit = await db.AuditLogs.SingleAsync(a => a.TargetId == step.Id.ToString());
        Assert.Equal("DocumentApproved", audit.Action);
    }

    [Fact]
    public void ApproveStepRequestDto_Enforces2000CharacterCommentLimit()
    {
        var validRequest = new ApproveStepRequestDto { Comment = new string('x', 2000) };
        var validResults = new List<ValidationResult>();
        Assert.True(Validator.TryValidateObject(
            validRequest,
            new ValidationContext(validRequest),
            validResults,
            validateAllProperties: true));

        var invalidRequest = new ApproveStepRequestDto { Comment = new string('x', 2001) };
        var invalidResults = new List<ValidationResult>();
        Assert.False(Validator.TryValidateObject(
            invalidRequest,
            new ValidationContext(invalidRequest),
            invalidResults,
            validateAllProperties: true));
    }

    [Fact]
    public async Task Test2_ApproveStep_WrongReviewer_Returns403AndLeavesStepUnchanged()
    {
        await using var db = CreateAppDb();
        var (_, reviewerB, item, step) = await SeedSingleStepAsync(db);
        var controller = CreateController(db, reviewerB);

        var actionResult = await controller.ApproveStep(
            step.Id,
            new ApproveStepRequestDto { Comment = "Trying to approve" });

        var forbiddenResult = Assert.IsType<ObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbiddenResult.StatusCode);

        var savedStep = await db.ApprovalSteps.SingleAsync(s => s.Id == step.Id);
        Assert.Equal(ApprovalStepStatus.Pending, savedStep.Status);
        Assert.Null(savedStep.ApprovedByUserId);
        Assert.Null(savedStep.ReviewedAtUtc);

        var savedItem = await db.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.InReview, savedItem.Status);
    }

    [Fact]
    public async Task Test3_ApproveStep_DuplicateApproval_Returns409AndPreservesOriginalApproval()
    {
        await using var db = CreateAppDb();
        var (reviewerA, _, _, step) = await SeedSingleStepAsync(db);
        var firstTime = FixedNowUtc;
        var secondTime = FixedNowUtc.AddMinutes(10);

        var firstController = CreateController(db, reviewerA, new FixedTimeProvider(firstTime));
        var firstResult = await firstController.ApproveStep(
            step.Id,
            new ApproveStepRequestDto { Comment = "Initial approval" });
        Assert.IsType<OkObjectResult>(firstResult.Result);

        var secondController = CreateController(db, reviewerA, new FixedTimeProvider(secondTime));
        var secondResult = await secondController.ApproveStep(
            step.Id,
            new ApproveStepRequestDto { Comment = "Duplicate approval" });

        Assert.IsType<ConflictObjectResult>(secondResult.Result);

        var savedStep = await db.ApprovalSteps.SingleAsync(s => s.Id == step.Id);
        Assert.Equal(ApprovalStepStatus.Approved, savedStep.Status);
        Assert.Equal(reviewerA.Id, savedStep.ApprovedByUserId);
        Assert.Equal(firstTime.UtcDateTime, savedStep.ReviewedAtUtc);
        Assert.Equal("Initial approval", savedStep.DecisionComment);

        var approvalAuditCount = await db.AuditLogs.CountAsync(a => a.TargetId == step.Id.ToString());
        Assert.Equal(1, approvalAuditCount);
    }

    [Fact]
    public async Task ApproveStep_Unauthenticated_Returns401AndRequiresReviewerRole()
    {
        await using var db = CreateAppDb();
        var (_, _, _, step) = await SeedSingleStepAsync(db);
        var controller = CreateController(db, actingUser: null);

        var actionResult = await controller.ApproveStep(step.Id);
        Assert.IsType<UnauthorizedObjectResult>(actionResult.Result);

        var method = typeof(ApprovalStepsController).GetMethod(nameof(ApprovalStepsController.ApproveStep));
        var authorizeAttr = method?.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorizeAttr);
        Assert.Equal(AppRoles.Reviewer, authorizeAttr!.Roles);
    }

    [Fact]
    public async Task ApproveStep_InvalidStepId_Returns404()
    {
        await using var db = CreateAppDb();
        var (reviewerA, _, _, _) = await SeedSingleStepAsync(db);
        var controller = CreateController(db, reviewerA);

        var actionResult = await controller.ApproveStep(Guid.NewGuid());
        Assert.IsType<NotFoundObjectResult>(actionResult.Result);
    }

    [Fact]
    public async Task ApproveStep_NonFinalSequentialStep_KeepsChecklistItemInReviewUntilAllStepsApproved()
    {
        await using var db = CreateAppDb();
        var (reviewerA, reviewerB, item, step1) = await SeedSingleStepAsync(db);

        var step2 = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            CaseChecklistItemId = item.Id,
            OnboardingCaseId = step1.OnboardingCaseId,
            DocumentId = step1.DocumentId,
            DocumentVersionId = step1.DocumentVersionId,
            DocumentVersionNumber = 1,
            ReviewerId = reviewerB.Id,
            SequenceOrder = 2,
            Status = ApprovalStepStatus.Pending
        };
        db.ApprovalSteps.Add(step2);
        await db.SaveChangesAsync();

        var controllerA = CreateController(db, reviewerA);
        var res1 = await controllerA.ApproveStep(step1.Id);
        var ok1 = Assert.IsType<OkObjectResult>(res1.Result);
        var dto1 = Assert.IsType<ApproveStepResponseDto>(ok1.Value);

        Assert.Equal(OnboardingItemStatuses.InReview, dto1.ChecklistItemStatus);
        var itemAfterStep1 = await db.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.InReview, itemAfterStep1.Status);

        var controllerB = CreateController(db, reviewerB);
        var res2 = await controllerB.ApproveStep(step2.Id);
        var ok2 = Assert.IsType<OkObjectResult>(res2.Result);
        var dto2 = Assert.IsType<ApproveStepResponseDto>(ok2.Value);

        Assert.Equal(OnboardingItemStatuses.Approved, dto2.ChecklistItemStatus);
        var itemAfterStep2 = await db.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.Approved, itemAfterStep2.Status);
    }

    [Fact]
    public async Task ApproveStep_ConcurrentRequests_AllowsOnlyOneApproval()
    {
        var dbName = Guid.NewGuid().ToString();
        Guid reviewerAId;
        Guid stepId;

        await using (var seedDb = CreateAppDb(dbName))
        {
            var (reviewerA, _, _, step) = await SeedSingleStepAsync(seedDb);
            reviewerAId = reviewerA.Id;
            stepId = step.Id;
        }

        await using var db1 = CreateAppDb(dbName);
        await using var db2 = CreateAppDb(dbName);

        var service1 = new ApprovalService(db1, new FixedTimeProvider(FixedNowUtc));
        var service2 = new ApprovalService(db2, new FixedTimeProvider(FixedNowUtc));

        var command = new ApproveStepCommand(stepId, reviewerAId, "Concurrent approval");

        var results = await Task.WhenAll(
            service1.ApproveStepAsync(command),
            service2.ApproveStepAsync(command));

        Assert.Equal(1, results.Count(r => r.Outcome == ApproveStepOutcome.Approved));
        Assert.Equal(1, results.Count(r => r.Outcome == ApproveStepOutcome.Conflict));
    }

    [Fact]
    public async Task Test6_ApproveStep_NonPendingRejectedStep_Returns409AndLeavesDatabaseUnchanged()
    {
        await using var db = CreateAppDb();
        var (reviewerA, _, item, step) = await SeedSingleStepAsync(db);
        step.Status = ApprovalStepStatus.Rejected;
        step.DecisionComment = "Missing signature";
        item.Status = OnboardingItemStatuses.NeedsCorrection;
        await db.SaveChangesAsync();

        var controller = CreateController(db, reviewerA);
        var actionResult = await controller.ApproveStep(
            step.Id,
            new ApproveStepRequestDto { Comment = "Trying to approve rejected step" });

        Assert.IsType<ConflictObjectResult>(actionResult.Result);

        var savedStep = await db.ApprovalSteps.SingleAsync(s => s.Id == step.Id);
        Assert.Equal(ApprovalStepStatus.Rejected, savedStep.Status);
        Assert.Null(savedStep.ApprovedByUserId);
        Assert.Null(savedStep.ReviewedAtUtc);
        Assert.Equal("Missing signature", savedStep.DecisionComment);

        var savedItem = await db.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.NeedsCorrection, savedItem.Status);
    }

    [Fact]
    public async Task ApproveStep_SkippedFutureStep_DoesNotBlockChecklistCompletion()
    {
        await using var db = CreateAppDb();
        var (reviewerA, reviewerB, item, step1) = await SeedSingleStepAsync(db);

        var skippedStep2 = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            CaseChecklistItemId = item.Id,
            OnboardingCaseId = step1.OnboardingCaseId,
            DocumentId = step1.DocumentId,
            DocumentVersionId = step1.DocumentVersionId,
            DocumentVersionNumber = 1,
            ReviewerId = reviewerB.Id,
            SequenceOrder = 2,
            Status = ApprovalStepStatus.Skipped
        };
        db.ApprovalSteps.Add(skippedStep2);
        await db.SaveChangesAsync();

        var controller = CreateController(db, reviewerA);
        var res = await controller.ApproveStep(step1.Id);
        var okResult = Assert.IsType<OkObjectResult>(res.Result);
        var dto = Assert.IsType<ApproveStepResponseDto>(okResult.Value);

        Assert.Equal(OnboardingItemStatuses.Approved, dto.ChecklistItemStatus);
        var savedItem = await db.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.Approved, savedItem.Status);
    }

    [Fact]
    public async Task ApproveStep_RejectedOlderStepWithoutDocumentVersionDoesNotBlockChecklistCompletion()
    {
        await using var db = CreateAppDb();
        var (reviewerA, reviewerB, item, pendingStep) = await SeedSingleStepAsync(db);
        pendingStep.DocumentVersionId = null;
        pendingStep.SequenceOrder = 2;

        db.ApprovalSteps.Add(new ApprovalStep
        {
            Id = Guid.NewGuid(),
            CaseChecklistItemId = item.Id,
            OnboardingCaseId = pendingStep.OnboardingCaseId,
            DocumentId = pendingStep.DocumentId,
            DocumentVersionId = null,
            ReviewerId = reviewerB.Id,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Rejected,
            DecisionComment = "An older version was rejected."
        });
        await db.SaveChangesAsync();

        var controller = CreateController(db, reviewerA);
        var result = await controller.ApproveStep(pendingStep.Id);
        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<ApproveStepResponseDto>(okResult.Value);

        Assert.Equal(OnboardingItemStatuses.Approved, response.ChecklistItemStatus);
        var savedItem = await db.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.Approved, savedItem.Status);
    }
}
