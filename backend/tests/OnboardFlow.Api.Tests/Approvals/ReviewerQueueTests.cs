using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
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
using OnboardFlow.Api.Modules.Documents.Domain;
using OnboardFlow.Api.Modules.Documents.Infrastructure;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests.Approvals;

public class ReviewerQueueTests
{
    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 10, 21, 10, 0, 0, TimeSpan.Zero); // Wednesday in Oct 2026 (Monday = Oct 19)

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

    private static DocumentsDbContext CreateDocumentsDb()
    {
        var options = new DbContextOptionsBuilder<DocumentsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new DocumentsDbContext(options);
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

    private static ApprovalsController CreateController(
        AppDbContext appDb,
        DocumentsDbContext docsDb,
        User actingUser)
    {
        var documentReader = new DocumentReader(docsDb);
        var routingService = new ApprovalRoutingService(appDb, documentReader);
        var queueService = new ReviewerQueueService(appDb, documentReader, new FixedTimeProvider(FixedNowUtc));

        return new ApprovalsController(routingService, queueService)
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

    private static async Task<(
        User ClientUser,
        User ReviewerA,
        User ReviewerB,
        ApprovalStep OverdueStepA,
        ApprovalStep UpcomingStepA,
        ApprovalStep ApprovedStepA,
        ApprovalStep RejectedStepA,
        ApprovalStep ReassignedStepA,
        ApprovalStep PendingStepB)> SeedQueueScenarioAsync(AppDbContext appDb, DocumentsDbContext docsDb)
    {
        var org = new ClientOrganisation
        {
            Id = Guid.NewGuid(),
            Name = "Ceylon Exports (Pvt) Ltd",
            Category = "Enterprise",
            ContactName = "Nimali Perera",
            ContactEmail = "nimali@example.com"
        };
        appDb.ClientOrganisations.Add(org);

        var clientType = new ClientType
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise"
        };
        appDb.ClientTypes.Add(clientType);

        var clientUser = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Nimali Perera",
            Email = "nimali@example.com",
            Role = AppRoles.Client,
            ClientOrganisationId = org.Id,
            IsActive = true
        };
        var ownerUser = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Kasun Jayawardena",
            Email = "kasun@onboardflow.com",
            Role = AppRoles.OnboardingManager,
            IsActive = true
        };
        var reviewerA = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Rowan Ellis",
            Email = "rowan.ellis@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };
        var reviewerB = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Amara Silva",
            Email = "amara@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };
        appDb.Users.AddRange(clientUser, ownerUser, reviewerA, reviewerB);

        var caseEntity = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "ONB-0248",
            ClientOrganisationId = org.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = ownerUser.Id,
            TargetCompletionDate = FixedNowUtc.UtcDateTime.Date.AddDays(5),
            Status = "In review"
        };
        appDb.OnboardingCases.Add(caseEntity);

        var agreementItem = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            DocumentName = "Signed agreement",
            ReviewerName = "Legal",
            AssignedReviewerId = reviewerA.Id,
            Status = OnboardingItemStatuses.InReview,
            OrderIndex = 1,
            DueDate = FixedNowUtc.UtcDateTime.Date
        };
        var overdueItem = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            DocumentName = "Tax clearance certificate",
            ReviewerName = "Finance",
            AssignedReviewerId = reviewerA.Id,
            Status = OnboardingItemStatuses.InReview,
            OrderIndex = 2,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(-3)
        };
        var approvedItem = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            DocumentName = "Business registration",
            ReviewerName = "Legal",
            AssignedReviewerId = reviewerA.Id,
            Status = OnboardingItemStatuses.Approved,
            OrderIndex = 3,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(-1)
        };
        var rejectedItem = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            DocumentName = "Board resolution",
            ReviewerName = "Legal",
            AssignedReviewerId = reviewerA.Id,
            Status = OnboardingItemStatuses.NeedsCorrection,
            OrderIndex = 4,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(1)
        };
        var otherReviewerItem = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            DocumentName = "Director ID",
            ReviewerName = "Legal",
            AssignedReviewerId = reviewerB.Id,
            Status = OnboardingItemStatuses.InReview,
            OrderIndex = 5,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(2)
        };
        appDb.OnboardingCaseItems.AddRange(agreementItem, overdueItem, approvedItem, rejectedItem, otherReviewerItem);

        // Store real document versions in DocumentsDbContext
        var uploadedAgreementAt = new DateTime(2026, 10, 18, 9, 15, 0, DateTimeKind.Utc);
        var agreementDoc = new Document
        {
            Id = Guid.NewGuid(),
            CaseId = caseEntity.Id,
            ChecklistItemId = agreementItem.Id,
            CreatedBy = clientUser.Id,
            CreatedAt = uploadedAgreementAt
        };
        var agreementVersion = new DocumentVersion
        {
            Id = Guid.NewGuid(),
            DocumentId = agreementDoc.Id,
            VersionNumber = 2,
            OriginalFileName = "agreement-v2.pdf",
            BlobName = "cases/onb-0248/agreement-v2.pdf",
            ContentType = "application/pdf",
            SizeBytes = 2048,
            Sha256 = "abc123",
            UploadedBy = clientUser.Id,
            UploadedAt = uploadedAgreementAt
        };

        var uploadedTaxAt = new DateTime(2026, 10, 16, 11, 30, 0, DateTimeKind.Utc);
        var taxDoc = new Document
        {
            Id = Guid.NewGuid(),
            CaseId = caseEntity.Id,
            ChecklistItemId = overdueItem.Id,
            CreatedBy = clientUser.Id,
            CreatedAt = uploadedTaxAt
        };
        var taxVersion = new DocumentVersion
        {
            Id = Guid.NewGuid(),
            DocumentId = taxDoc.Id,
            VersionNumber = 1,
            OriginalFileName = "tax-clearance.pdf",
            BlobName = "cases/onb-0248/tax-clearance.pdf",
            ContentType = "application/pdf",
            SizeBytes = 1024,
            Sha256 = "def456",
            UploadedBy = clientUser.Id,
            UploadedAt = uploadedTaxAt
        };

        docsDb.Documents.AddRange(agreementDoc, taxDoc);
        docsDb.DocumentVersions.AddRange(agreementVersion, taxVersion);
        await docsDb.SaveChangesAsync();

        var overdueStepA = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            CaseChecklistItemId = overdueItem.Id,
            DocumentId = taxDoc.Id,
            DocumentVersionId = taxVersion.Id,
            DocumentVersionNumber = 1,
            ReviewerId = reviewerA.Id,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Pending,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(-3),
            CreatedAtUtc = uploadedTaxAt
        };

        var upcomingStepA = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            CaseChecklistItemId = agreementItem.Id,
            DocumentId = agreementDoc.Id,
            DocumentVersionId = agreementVersion.Id,
            DocumentVersionNumber = 2,
            ReviewerId = reviewerA.Id,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Pending,
            DueDate = FixedNowUtc.UtcDateTime.Date, // Due today
            CreatedAtUtc = uploadedAgreementAt
        };

        var approvedStepA = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            CaseChecklistItemId = approvedItem.Id,
            DocumentVersionNumber = 1,
            ReviewerId = reviewerA.Id,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Approved,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(-1),
            ReviewedAtUtc = FixedNowUtc.UtcDateTime.AddHours(-4), // This week (Wednesday)
            CreatedAtUtc = FixedNowUtc.UtcDateTime.AddDays(-2)
        };

        var rejectedStepA = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            CaseChecklistItemId = rejectedItem.Id,
            DocumentVersionNumber = 1,
            ReviewerId = reviewerA.Id,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Rejected,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(1),
            ReviewedAtUtc = FixedNowUtc.UtcDateTime.AddDays(-1), // Tuesday of same week
            CreatedAtUtc = FixedNowUtc.UtcDateTime.AddDays(-3)
        };

        var reassignedStepA = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            CaseChecklistItemId = otherReviewerItem.Id,
            DocumentVersionNumber = 1,
            ReviewerId = reviewerA.Id,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Reassigned,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(2),
            CreatedAtUtc = FixedNowUtc.UtcDateTime.AddDays(-2)
        };

        var pendingStepB = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseEntity.Id,
            CaseChecklistItemId = otherReviewerItem.Id,
            DocumentVersionNumber = 1,
            ReviewerId = reviewerB.Id,
            SequenceOrder = 2,
            Status = ApprovalStepStatus.Pending,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(2),
            CreatedAtUtc = FixedNowUtc.UtcDateTime.AddDays(-1)
        };

        appDb.ApprovalSteps.AddRange(
            overdueStepA,
            upcomingStepA,
            approvedStepA,
            rejectedStepA,
            reassignedStepA,
            pendingStepB);
        await appDb.SaveChangesAsync();

        return (clientUser, reviewerA, reviewerB, overdueStepA, upcomingStepA, approvedStepA, rejectedStepA, reassignedStepA, pendingStepB);
    }

    [Fact]
    public async Task GetMyQueue_ReturnsOnlyPendingStepsAssignedToAuthenticatedReviewer()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (clientUser, reviewerA, _, overdueStepA, upcomingStepA, approvedStepA, rejectedStepA, reassignedStepA, pendingStepB) =
            await SeedQueueScenarioAsync(appDb, docsDb);

        var controller = CreateController(appDb, docsDb, reviewerA);

        // Act
        var actionResult = await controller.GetMyQueue();

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var response = Assert.IsType<ReviewerQueueResponseDto>(okResult.Value);

        // Excludes Approved, Rejected, Reassigned, and Reviewer B's Pending step
        Assert.Equal(2, response.Items.Count);
        var returnedIds = response.Items.Select(i => i.ApprovalStepId).ToList();
        Assert.Contains(overdueStepA.Id, returnedIds);
        Assert.Contains(upcomingStepA.Id, returnedIds);
        Assert.DoesNotContain(approvedStepA.Id, returnedIds);
        Assert.DoesNotContain(rejectedStepA.Id, returnedIds);
        Assert.DoesNotContain(reassignedStepA.Id, returnedIds);
        Assert.DoesNotContain(pendingStepB.Id, returnedIds);

        // Ordered overdue first, then earliest due date
        Assert.Equal(overdueStepA.Id, response.Items[0].ApprovalStepId);
        Assert.Equal(upcomingStepA.Id, response.Items[1].ApprovalStepId);

        // Summary KPIs
        Assert.Equal(2, response.Summary.PendingCount);
        Assert.Equal(1, response.Summary.DueTodayCount);
        Assert.Equal(1, response.Summary.OverdueCount);
        Assert.Equal(3, response.Summary.OldestOverdueDays);
        Assert.Equal(2, response.Summary.CompletedThisWeekCount);

        // Required acceptance criteria row fields are populated
        var dueTodayRow = response.Items[1];
        Assert.Equal("ONB-0248", dueTodayRow.CaseCode);
        Assert.Equal("Ceylon Exports (Pvt) Ltd", dueTodayRow.ClientOrganisationName);
        Assert.Equal("Signed agreement", dueTodayRow.ChecklistItemName);
        Assert.Equal("agreement-v2.pdf", dueTodayRow.FileName);
        Assert.Equal(2, dueTodayRow.VersionNumber);
        Assert.Equal("Legal review", dueTodayRow.StageName);
        Assert.Equal(clientUser.FullName, dueTodayRow.UploadedByName);
        Assert.Equal(new DateTime(2026, 10, 18, 9, 15, 0, DateTimeKind.Utc), dueTodayRow.UploadedAt);
        Assert.Equal(FixedNowUtc.UtcDateTime.Date, dueTodayRow.DueDate);
        Assert.False(dueTodayRow.IsOverdue);
        Assert.Equal("In review", dueTodayRow.Status);

        var overdueRow = response.Items[0];
        Assert.True(overdueRow.IsOverdue);
        Assert.Equal("Overdue", overdueRow.Status);
        Assert.Equal("Finance review", overdueRow.StageName);
    }

    [Fact]
    public async Task GetMyQueue_FiltersBySearchAndDueDate_WhilePreservingSummary()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, reviewerA, _, overdueStepA, upcomingStepA, _, _, _, _) =
            await SeedQueueScenarioAsync(appDb, docsDb);

        var controller = CreateController(appDb, docsDb, reviewerA);

        // Act: filter by search
        var searchResult = await controller.GetMyQueue(search: "agreement");
        var searchOk = Assert.IsType<OkObjectResult>(searchResult.Result);
        var searchDto = Assert.IsType<ReviewerQueueResponseDto>(searchOk.Value);

        Assert.Single(searchDto.Items);
        Assert.Equal(upcomingStepA.Id, searchDto.Items[0].ApprovalStepId);
        Assert.Equal(2, searchDto.Summary.PendingCount);

        // Act: filter by overdueOnly
        var overdueResult = await controller.GetMyQueue(overdueOnly: true);
        var overdueOk = Assert.IsType<OkObjectResult>(overdueResult.Result);
        var overdueDto = Assert.IsType<ReviewerQueueResponseDto>(overdueOk.Value);

        Assert.Single(overdueDto.Items);
        Assert.Equal(overdueStepA.Id, overdueDto.Items[0].ApprovalStepId);
    }

    [Fact]
    public async Task GetMyQueueItem_WhenStepBelongsToAnotherReviewer_Returns403Forbidden()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, _, reviewerB, overdueStepA, _, _, _, _, _) =
            await SeedQueueScenarioAsync(appDb, docsDb);

        var controller = CreateController(appDb, docsDb, reviewerB);

        // Act
        var result = await controller.GetMyQueueItem(overdueStepA.Id);

        // Assert
        var forbiddenResult = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbiddenResult.StatusCode);
    }

    [Fact]
    public async Task GetMyQueueItem_WhenStepNoLongerPending_Returns409Conflict()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, reviewerA, _, _, _, approvedStepA, _, reassignedStepA, _) =
            await SeedQueueScenarioAsync(appDb, docsDb);

        var controller = CreateController(appDb, docsDb, reviewerA);

        // Act & Assert Approved
        var approvedCall = await controller.GetMyQueueItem(approvedStepA.Id);
        var approvedConflict = Assert.IsType<ConflictObjectResult>(approvedCall.Result);
        Assert.Equal(StatusCodes.Status409Conflict, approvedConflict.StatusCode);

        // Act & Assert Reassigned
        var reassignedCall = await controller.GetMyQueueItem(reassignedStepA.Id);
        Assert.IsType<ConflictObjectResult>(reassignedCall.Result);
    }

    [Fact]
    public async Task GetMyQueueItem_WhenStepDoesNotExist_Returns404NotFound()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, reviewerA, _, _, _, _, _, _, _) =
            await SeedQueueScenarioAsync(appDb, docsDb);

        var controller = CreateController(appDb, docsDb, reviewerA);

        // Act
        var result = await controller.GetMyQueueItem(Guid.NewGuid());

        // Assert
        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [Fact]
    public async Task GetMyQueueItem_WhenValidPendingOwner_ReturnsFullDetailMetadata()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (clientUser, reviewerA, _, _, upcomingStepA, _, _, _, _) =
            await SeedQueueScenarioAsync(appDb, docsDb);

        var controller = CreateController(appDb, docsDb, reviewerA);

        // Act
        var result = await controller.GetMyQueueItem(upcomingStepA.Id);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<ReviewTaskDetailDto>(okResult.Value);

        Assert.Equal(upcomingStepA.Id, detail.ApprovalStepId);
        Assert.Equal("ONB-0248", detail.CaseCode);
        Assert.Equal("Ceylon Exports (Pvt) Ltd", detail.ClientOrganisationName);
        Assert.Equal("Signed agreement", detail.ChecklistItemName);
        Assert.Equal("agreement-v2.pdf", detail.FileName);
        Assert.Equal(2, detail.VersionNumber);
        Assert.Equal(clientUser.FullName, detail.UploadedByName);
        Assert.Equal("Legal review", detail.StageName);
        Assert.Equal(1, detail.StepNumber);
        Assert.Equal(1, detail.TotalSteps);
        Assert.Equal(reviewerA.FullName, detail.AssignedReviewerName);
        Assert.Equal("In review", detail.Status);
        Assert.False(string.IsNullOrWhiteSpace(detail.ChecklistInstructions));
    }

    [Theory]
    [InlineData(nameof(ApprovalsController.GetMyQueue), AppRoles.Reviewer, true)]
    [InlineData(nameof(ApprovalsController.GetMyQueue), AppRoles.Client, false)]
    [InlineData(nameof(ApprovalsController.GetMyQueue), AppRoles.OnboardingManager, false)]
    [InlineData(nameof(ApprovalsController.GetMyQueue), AppRoles.Administrator, false)]
    [InlineData(nameof(ApprovalsController.GetMyQueueItem), AppRoles.Reviewer, true)]
    [InlineData(nameof(ApprovalsController.GetMyQueueItem), AppRoles.Client, false)]
    [InlineData(nameof(ApprovalsController.GetMyQueueItem), AppRoles.OnboardingManager, false)]
    [InlineData(nameof(ApprovalsController.GetMyQueueItem), AppRoles.Administrator, false)]
    public void QueueEndpoints_Authorization_EnforcesReviewerRoleOnly(string actionName, string role, bool shouldSucceed)
    {
        var method = typeof(ApprovalsController).GetMethod(actionName);
        Assert.NotNull(method);

        var authorizeAttr = method!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorizeAttr);
        Assert.NotNull(authorizeAttr!.Roles);

        var allowedRoles = authorizeAttr.Roles!
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var requirement = new RolesAuthorizationRequirement(allowedRoles);
        var principal = CreatePrincipal(Guid.NewGuid(), "Test User", "test@onboardflow.com", role);

        var isAuthorized = allowedRoles.Any(r => principal.IsInRole(r));
        Assert.Equal(shouldSucceed, isAuthorized);
        Assert.Single(requirement.AllowedRoles);
        Assert.Contains(AppRoles.Reviewer, requirement.AllowedRoles);
    }
}
