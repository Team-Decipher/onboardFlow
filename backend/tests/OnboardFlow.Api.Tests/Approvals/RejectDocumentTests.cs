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
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Services;
using OnboardFlow.Api.Modules.Approvals.Validators;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;

namespace OnboardFlow.Api.Tests.Approvals;

public class RejectDocumentTests
{
    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 10, 21, 12, 30, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private static AppDbContext CreateAppDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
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

    private static ApprovalsController CreateController(AppDbContext appDb, User actingUser)
    {
        var timeProvider = new FixedTimeProvider(FixedNowUtc);
        var routingService = new ApprovalRoutingService(appDb);
        var queueService = new ReviewerQueueService(appDb, null, timeProvider);
        var decisionService = new ApprovalDecisionService(appDb, new RejectDocumentRequestValidator(), timeProvider);

        return new ApprovalsController(routingService, queueService, decisionService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = CreatePrincipal(actingUser.Id, actingUser.FullName, actingUser.Email, actingUser.Role)
                }
            }
        };
    }

    private static async Task<(User AssignedReviewer, User OtherReviewer, OnboardingCaseItem Item, ApprovalStep Step, Guid DocumentId)>
        SeedPendingReviewAsync(AppDbContext appDb)
    {
        var org = new ClientOrganisation
        {
            Id = Guid.NewGuid(),
            Name = "Ceylon Exports",
            ContactName = "Nimali Perera",
            ContactEmail = "nimali@ceylonexports.lk"
        };

        var client = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Nimali Perera",
            Email = "nimali@ceylonexports.lk",
            Role = AppRoles.Client,
            IsActive = true
        };

        var assignedReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Amara Silva",
            Email = "amara.silva@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var otherReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Kasun Jayawardena",
            Email = "kasun@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var onboardingCase = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "ONB-0248",
            ClientOrganisationId = org.Id,
            ClientOrganisation = org,
            OwnerUserId = client.Id,
            OwnerUser = client,
            Status = "In review"
        };

        var item = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            OnboardingCase = onboardingCase,
            DocumentName = "Signed agreement",
            Status = OnboardingItemStatuses.InReview,
            AssignedReviewerId = assignedReviewer.Id,
            AssignedReviewer = assignedReviewer,
            ReviewerName = "Legal",
            UploadedFileName = "agreement-v2.pdf"
        };

        var documentId = Guid.NewGuid();
        var step = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            CaseChecklistItemId = item.Id,
            CaseChecklistItem = item,
            OnboardingCaseId = onboardingCase.Id,
            OnboardingCase = onboardingCase,
            DocumentId = documentId,
            DocumentVersionId = Guid.NewGuid(),
            DocumentVersionNumber = 2,
            ReviewerId = assignedReviewer.Id,
            Reviewer = assignedReviewer,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Pending,
            DueDate = FixedNowUtc.UtcDateTime.Date
        };

        appDb.ClientOrganisations.Add(org);
        appDb.Users.AddRange(client, assignedReviewer, otherReviewer);
        appDb.OnboardingCases.Add(onboardingCase);
        appDb.OnboardingCaseItems.Add(item);
        appDb.ApprovalSteps.Add(step);
        await appDb.SaveChangesAsync();

        return (assignedReviewer, otherReviewer, item, step, documentId);
    }

    [Fact]
    public async Task RejectDocument_WithValidComment_UpdatesStepChecklistAuditAndQueue()
    {
        await using var appDb = CreateAppDb();
        var (assignedReviewer, _, item, step, documentId) = await SeedPendingReviewAsync(appDb);
        var controller = CreateController(appDb, assignedReviewer);

        const string comment = "Authorised signatory signature and date are missing on page 4.";
        var actionResult = await controller.RejectDocument(
            documentId,
            new RejectDocumentRequestDto { RejectionComment = $"  {comment}  " });

        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var payload = Assert.IsType<RejectDocumentResponseDto>(okResult.Value);

        Assert.Equal(step.Id, payload.ApprovalStepId);
        Assert.Equal(documentId, payload.DocumentId);
        Assert.Equal("Rejected", payload.StepStatus);
        Assert.Equal(OnboardingItemStatuses.Rejected, payload.ChecklistItemStatus);
        Assert.Equal(comment, payload.RejectionComment);
        Assert.Equal(assignedReviewer.Id, payload.RejectedById);
        Assert.Equal("Amara Silva", payload.RejectedByName);
        Assert.Equal(FixedNowUtc.UtcDateTime, payload.RejectedAtUtc);

        var updatedStep = await appDb.ApprovalSteps.SingleAsync(s => s.Id == step.Id);
        Assert.Equal(ApprovalStepStatus.Rejected, updatedStep.Status);
        Assert.Equal(comment, updatedStep.DecisionComment);
        Assert.Equal(FixedNowUtc.UtcDateTime, updatedStep.ReviewedAtUtc);

        var updatedItem = await appDb.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.Rejected, updatedItem.Status);

        var audit = await appDb.AuditLogs.SingleAsync();
        Assert.Equal("DocumentRejected", audit.Action);
        Assert.Equal(assignedReviewer.Id.ToString(), audit.ActorId);
        Assert.Equal("Amara Silva", audit.ActorName);
        Assert.Equal(step.OnboardingCaseId, audit.RelatedCaseId);
        Assert.Contains(comment, audit.Details);

        var queueCall = await controller.GetMyQueue();
        var queueOk = Assert.IsType<OkObjectResult>(queueCall.Result);
        var queue = Assert.IsType<ReviewerQueueResponseDto>(queueOk.Value);
        Assert.Empty(queue.Items);
        Assert.Equal(0, queue.Summary.PendingCount);
        Assert.Equal(1, queue.Summary.CompletedThisWeekCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public async Task RejectDocument_WithEmptyOrWhitespaceComment_Returns400AndLeavesStateUnchanged(string? invalidComment)
    {
        await using var appDb = CreateAppDb();
        var (assignedReviewer, _, item, step, documentId) = await SeedPendingReviewAsync(appDb);
        var controller = CreateController(appDb, assignedReviewer);

        var actionResult = await controller.RejectDocument(
            documentId,
            new RejectDocumentRequestDto { RejectionComment = invalidComment });

        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);

        var unchangedStep = await appDb.ApprovalSteps.SingleAsync(s => s.Id == step.Id);
        Assert.Equal(ApprovalStepStatus.Pending, unchangedStep.Status);
        Assert.Null(unchangedStep.DecisionComment);
        Assert.Null(unchangedStep.ReviewedAtUtc);

        var unchangedItem = await appDb.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.InReview, unchangedItem.Status);
        Assert.Empty(appDb.AuditLogs);
    }

    [Fact]
    public async Task RejectDocument_ByDifferentReviewer_Returns403ForbiddenAndLeavesStateUnchanged()
    {
        await using var appDb = CreateAppDb();
        var (_, otherReviewer, item, step, documentId) = await SeedPendingReviewAsync(appDb);
        var controller = CreateController(appDb, otherReviewer);

        var actionResult = await controller.RejectDocument(
            documentId,
            new RejectDocumentRequestDto { RejectionComment = "Trying to reject someone else's document." });

        var forbidden = Assert.IsType<ObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);

        var unchangedStep = await appDb.ApprovalSteps.SingleAsync(s => s.Id == step.Id);
        Assert.Equal(ApprovalStepStatus.Pending, unchangedStep.Status);
        var unchangedItem = await appDb.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.InReview, unchangedItem.Status);
        Assert.Empty(appDb.AuditLogs);
    }

    [Fact]
    public async Task RejectDocument_WhenDocumentNotFound_Returns404NotFound()
    {
        await using var appDb = CreateAppDb();
        var (assignedReviewer, _, _, _, _) = await SeedPendingReviewAsync(appDb);
        var controller = CreateController(appDb, assignedReviewer);

        var actionResult = await controller.RejectDocument(
            Guid.NewGuid(),
            new RejectDocumentRequestDto { RejectionComment = "Missing document." });

        Assert.IsType<NotFoundObjectResult>(actionResult.Result);
    }

    [Fact]
    public void RejectDocument_EndpointRequiresReviewerRole()
    {
        var method = typeof(ApprovalsController).GetMethod(nameof(ApprovalsController.RejectDocument));
        Assert.NotNull(method);

        var authorizeAttr = method!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorizeAttr);
        Assert.Equal(AppRoles.Reviewer, authorizeAttr!.Roles);
    }
}
