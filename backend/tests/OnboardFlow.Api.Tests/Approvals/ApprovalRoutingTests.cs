using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Controllers;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Services;
using OnboardFlow.Api.Modules.Approvals.Validators;
using OnboardFlow.Api.Modules.Cases.Repositories;
using OnboardFlow.Api.Modules.Cases.Services;
using OnboardFlow.Api.Modules.Documents.Application.Abstractions;
using OnboardFlow.Api.Modules.Documents.Application.Services;
using OnboardFlow.Api.Modules.Documents.Application.Storage;
using OnboardFlow.Api.Modules.Documents.Application.Validation;
using OnboardFlow.Api.Modules.Documents.Contracts;
using OnboardFlow.Api.Modules.Documents.Infrastructure;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.Onboarding.Services;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests.Approvals;

public class ApprovalRoutingTests
{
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

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public Guid? UserId { get; set; }
        public string Role { get; set; } = AppRoles.Client;
        public bool IsInRole(string role) => string.Equals(Role, role, StringComparison.Ordinal);
    }

    private static ClaimsPrincipal CreatePrincipal(Guid userId, string fullName, string email, string role, Guid? clientOrgId = null)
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

        if (clientOrgId.HasValue)
        {
            claims.Add(new Claim("clientOrganisationId", clientOrgId.Value.ToString()));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private static async Task<(
        ClientOrganisation Org,
        User ClientUser,
        User ManagerUser,
        User ReviewerUser,
        User InactiveReviewer,
        OnboardingCase CaseEntity,
        OnboardingCaseItem ItemWithReviewer,
        OnboardingCaseItem ItemWithoutReviewer,
        OnboardingCaseItem ItemWithInactiveReviewer)> SeedScenarioAsync(AppDbContext appDb)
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
        var managerUser = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Kasun Jayawardena",
            Email = "kasun@example.com",
            Role = AppRoles.OnboardingManager,
            IsActive = true
        };
        var reviewerUser = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Rowan Ellis",
            Email = "rowan.ellis@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };
        var inactiveReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Ravindu Fernando",
            Email = "deactivated@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = false
        };
        appDb.Users.AddRange(clientUser, managerUser, reviewerUser, inactiveReviewer);

        var itemDueDate1 = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
        var itemDueDate2 = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);
        var itemDueDate3 = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);

        var caseId = Guid.NewGuid();
        var itemWithReviewer = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseId,
            DocumentName = "Business registration",
            IsRequired = true,
            OrderIndex = 1,
            Status = OnboardingItemStatuses.Missing,
            AssignedReviewerId = reviewerUser.Id,
            ReviewerName = reviewerUser.FullName,
            DueDate = itemDueDate1
        };

        var itemWithoutReviewer = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseId,
            DocumentName = "Bank account confirmation",
            IsRequired = true,
            OrderIndex = 2,
            Status = OnboardingItemStatuses.Missing,
            AssignedReviewerId = null,
            ReviewerName = null,
            DueDate = itemDueDate2
        };

        var itemWithInactiveReviewer = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseId,
            DocumentName = "Tax certificate",
            IsRequired = true,
            OrderIndex = 3,
            Status = OnboardingItemStatuses.Missing,
            AssignedReviewerId = inactiveReviewer.Id,
            ReviewerName = inactiveReviewer.FullName,
            DueDate = itemDueDate3
        };

        var onboardingCase = new OnboardingCase
        {
            Id = caseId,
            ReferenceCode = "ONB-0301",
            ClientOrganisationId = org.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = managerUser.Id,
            TargetCompletionDate = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc),
            Status = "In review",
            Items = new List<OnboardingCaseItem> { itemWithReviewer, itemWithoutReviewer, itemWithInactiveReviewer }
        };
        appDb.OnboardingCases.Add(onboardingCase);
        await appDb.SaveChangesAsync();

        return (org, clientUser, managerUser, reviewerUser, inactiveReviewer, onboardingCase, itemWithReviewer, itemWithoutReviewer, itemWithInactiveReviewer);
    }

    private static DocumentService CreateIntegratedDocumentService(
        AppDbContext appDb,
        DocumentsDbContext docsDb,
        User actingClient,
        OnboardingCase caseEntity,
        FakeFileStorage? storage = null)
    {
        var principal = CreatePrincipal(actingClient.Id, actingClient.FullName, actingClient.Email, AppRoles.Client, caseEntity.ClientOrganisationId);
        var httpContextAccessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        var documentReader = new DocumentReader(docsDb);
        var routingService = new ApprovalRoutingService(appDb, documentReader);
        var approvalRouter = new DocumentApprovalRouterAdapter(routingService, httpContextAccessor);

        return new DocumentService(
            docsDb,
            storage ?? new FakeFileStorage(),
            new PassThroughFileValidator(),
            new CaseAccessAdapter(appDb),
            new FakeCurrentUser { UserId = actingClient.Id, Role = AppRoles.Client },
            new AuditWriterAdapter(appDb, httpContextAccessor),
            NullLogger<DocumentService>.Instance,
            approvalRouter);
    }

    [Fact]
    public async Task UploadDocument_OnItemWithReviewer_CreatesPendingApprovalStep_SetsInReview_AndCopiesDueDate()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, clientUser, _, reviewerUser, _, caseEntity, itemWithReviewer, _, _) = await SeedScenarioAsync(appDb);

        var docService = CreateIntegratedDocumentService(appDb, docsDb, clientUser, caseEntity);
        var bytes = Encoding.UTF8.GetBytes("pdf-bytes");
        await using var stream = new MemoryStream(bytes);

        // Act
        var uploadResult = await docService.UploadAsync(new UploadDocumentCommand(
            caseEntity.Id,
            itemWithReviewer.Id,
            "business-registration.pdf",
            "application/pdf",
            bytes.Length,
            stream));

        // Assert upload & auto-routing response
        Assert.True(uploadResult.IsSuccess);
        Assert.Equal(201, uploadResult.StatusCode);
        Assert.NotNull(uploadResult.Value);
        Assert.True(uploadResult.Value!.Routed);
        Assert.Equal("In review", uploadResult.Value.ItemStatus);
        Assert.NotNull(uploadResult.Value.ApprovalStepId);
        Assert.Null(uploadResult.Value.RoutingWarning);

        // Assert ApprovalStep persisted with Pending status, SequenceOrder = 1, and copied DueDate
        var step = await appDb.ApprovalSteps.SingleAsync(s => s.Id == uploadResult.Value.ApprovalStepId);
        Assert.Equal(itemWithReviewer.Id, step.CaseChecklistItemId);
        Assert.Equal(caseEntity.Id, step.OnboardingCaseId);
        Assert.Equal(uploadResult.Value.DocumentId, step.DocumentId);
        Assert.NotNull(step.DocumentVersionId);
        Assert.Equal(reviewerUser.Id, step.ReviewerId);
        Assert.Equal(1, step.SequenceOrder);
        Assert.Equal(ApprovalStepStatus.Pending, step.Status);
        Assert.Equal(itemWithReviewer.DueDate, step.DueDate);

        // Assert checklist item status became "In review"
        var updatedItem = await appDb.OnboardingCaseItems.FindAsync(itemWithReviewer.Id);
        Assert.NotNull(updatedItem);
        Assert.Equal("In review", updatedItem!.Status);
        Assert.Equal("business-registration.pdf", updatedItem.UploadedFileName);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task CorrectedUpload_PreservesRejectedVersionAndRoutesNewVersionForReview(
        bool reviewerAvailable, bool reviewerAssigned)
    {
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, clientUser, _, reviewerUser, _, caseEntity, item, _, _) =
            await SeedScenarioAsync(appDb);
        var storage = new FakeFileStorage();
        var docService = CreateIntegratedDocumentService(
            appDb,
            docsDb,
            clientUser,
            caseEntity,
            storage);

        var originalBytes = Encoding.UTF8.GetBytes("original-document-version");
        await using var originalStream = new MemoryStream(originalBytes);
        var firstUpload = await docService.UploadAsync(new UploadDocumentCommand(
            caseEntity.Id,
            item.Id,
            "registration-original.pdf",
            "application/pdf",
            originalBytes.Length,
            originalStream));
        Assert.True(firstUpload.IsSuccess);
        Assert.True(firstUpload.Value!.Routed);

        var originalVersion = await docsDb.DocumentVersions.SingleAsync();
        var originalBlob = storage.Blobs[originalVersion.BlobName];
        const string correctionReason = "The signatory date is missing.";
        var decisionService = new ApprovalDecisionService(
            appDb,
            returnValidator: new ReturnForCorrectionRequestValidator());
        var returned = await decisionService.ReturnForCorrectionAsync(
            firstUpload.Value.DocumentId,
            reviewerUser.Id,
            reviewerUser.FullName,
            reviewerUser.Email,
            reviewerUser.Role,
            new ReturnForCorrectionRequestDto { Reason = correctionReason });
        Assert.Equal(ApprovalDecisionOutcome.Succeeded, returned.Outcome);

        var originalStep = await appDb.ApprovalSteps.SingleAsync();
        Assert.Equal(ApprovalStepStatus.Rejected, originalStep.Status);
        Assert.Equal(correctionReason, originalStep.DecisionComment);
        Assert.Equal(OnboardingItemStatuses.NeedsCorrection, item.Status);

        reviewerUser.IsActive = reviewerAvailable;
        if (!reviewerAssigned)
        {
            item.AssignedReviewerId = null;
        }
        await appDb.SaveChangesAsync();

        var documentReader = new DocumentReader(docsDb);
        var routingService = new ApprovalRoutingService(appDb, documentReader);
        var caseService = new OnboardingCaseService(appDb, documentReader, routingService);
        var correctedBytes = Encoding.UTF8.GetBytes("corrected-document-version");
        await using var correctedStream = new MemoryStream(correctedBytes);
        var correctedFileName = reviewerAssigned ? "registration-corrected.pdf" : "registration-original.pdf";
        var correctedUpload = await docService.UploadAsync(new UploadDocumentCommand(
            caseEntity.Id,
            item.Id,
            correctedFileName,
            "application/pdf",
            correctedBytes.Length,
            correctedStream,
            ExpectedVersion: 1));

        Assert.True(correctedUpload.IsSuccess);
        Assert.Equal(firstUpload.Value.DocumentId, correctedUpload.Value!.DocumentId);
        Assert.Equal(2, correctedUpload.Value.VersionNumber);
        Assert.Equal(reviewerAvailable, correctedUpload.Value.Routed);
        if (reviewerAvailable)
        {
            Assert.Equal("In review", correctedUpload.Value.ItemStatus);
        }
        else
        {
            Assert.NotNull(correctedUpload.Value.RoutingWarning);
            Assert.Equal(OnboardingItemStatuses.Submitted, correctedUpload.Value.ItemStatus);
            Assert.Equal(OnboardingItemStatuses.Submitted, await appDb.OnboardingCaseItems.AsNoTracking()
                .Where(i => i.Id == item.Id).Select(i => i.Status).SingleAsync());

            var unroutedCase = await caseService.GetCaseByIdAsync(caseEntity.Id);
            var unroutedItem = unroutedCase!.Items.Single(i => i.Id == item.Id);
            Assert.Equal(OnboardingItemStatuses.Submitted, unroutedItem.Status);
            Assert.True(unroutedItem.IsUnrouted);
            Assert.Null(unroutedCase.AttentionBannerMessage);
            Assert.Null(unroutedCase.AttentionBannerSubtitle);

            var caseQuery = new CaseQueryService(new CaseRepository(appDb));
            var summary = Assert.Single(await caseQuery.SearchCasesAsync(null, null, null, null));
            Assert.True(summary.IsUnrouted);
            Assert.Contains(correctedUpload.Value.RoutingWarning, summary.RoutingWarnings);

            var caseDetail = await caseQuery.GetCaseDetailByIdAsync(caseEntity.Id);
            Assert.Equal(OnboardingItemStatuses.Submitted, caseDetail!.ChecklistItems.Single(i => i.Id == item.Id).Status);

            await using var duplicateStream = new MemoryStream(correctedBytes);
            var duplicate = await docService.UploadAsync(new UploadDocumentCommand(
                caseEntity.Id, item.Id, "duplicate.pdf", "application/pdf", duplicateStream.Length, duplicateStream));
            Assert.Equal("document_not_replaceable", duplicate.ErrorCode);

            reviewerUser.IsActive = true;
            item.AssignedReviewerId = reviewerUser.Id;
            await appDb.SaveChangesAsync();
            var routed = await routingService.RouteDocumentToReviewerAsync(new RouteDocumentCommand(caseEntity.Id, item.Id));
            Assert.True(routed.Routed);
        }

        await using var staleStream = new MemoryStream(correctedBytes);
        var stale = await docService.UploadAsync(new UploadDocumentCommand(
            caseEntity.Id, item.Id, "stale.pdf", "application/pdf", staleStream.Length, staleStream, ExpectedVersion: 1));
        Assert.Equal("document_version_changed", stale.ErrorCode);
        Assert.Equal(originalBlob, storage.Blobs[originalVersion.BlobName]);
        Assert.Equal(1, await docsDb.Documents.CountAsync());
        Assert.Equal(2, await docsDb.DocumentVersions.CountAsync());

        var correctedVersion = await docsDb.DocumentVersions.SingleAsync(v => v.VersionNumber == 2);
        var steps = await appDb.ApprovalSteps.ToListAsync();
        Assert.Equal(2, steps.Count);
        var rejectedStep = Assert.Single(steps, s => s.DocumentVersionId == originalVersion.Id);
        var pendingStep = Assert.Single(steps, s => s.DocumentVersionId == correctedVersion.Id);
        Assert.Equal(ApprovalStepStatus.Rejected, rejectedStep.Status);
        Assert.Equal(ApprovalStepStatus.Pending, pendingStep.Status);
        Assert.Equal(2, pendingStep.DocumentVersionNumber);
        Assert.Equal(reviewerUser.Id, pendingStep.ReviewerId);

        var correctionDetail = await caseService.GetCaseByIdAsync(caseEntity.Id);
        var correctionItem = correctionDetail!.Items.Single(i => i.Id == item.Id);
        Assert.Equal(correctionReason, correctionItem.RejectionComment);
        Assert.Equal(reviewerUser.FullName, correctionItem.RejectionReviewerName);
        Assert.NotNull(correctionItem.RejectionReviewedAtUtc);
        Assert.Equal(ApprovalStepStatus.Pending.ToString(), correctionItem.CurrentApprovalStep!.Status);

        var approvalResult = await new ApprovalService(appDb).ApproveStepAsync(
            new ApproveStepCommand(
                pendingStep.Id,
                reviewerUser.Id,
                "Corrected version verified.",
                reviewerUser.FullName,
                reviewerUser.Email,
                reviewerUser.Role));
        Assert.Equal(ApproveStepOutcome.Approved, approvalResult.Outcome);
        Assert.Equal(OnboardingItemStatuses.Approved, approvalResult.Response!.ChecklistItemStatus);

        var updatedItem = await appDb.OnboardingCaseItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal(OnboardingItemStatuses.Approved, updatedItem.Status);
        Assert.Equal(correctedFileName, updatedItem.UploadedFileName);

        var approvedDetail = await caseService.GetCaseByIdAsync(caseEntity.Id);
        Assert.Equal(1, approvedDetail!.ApprovedCount);
        Assert.Equal(3, approvedDetail.TotalRequiredCount);
        Assert.Equal(33, approvedDetail.ProgressPercentage);
        Assert.Equal(correctionReason, approvedDetail.Items.Single(i => i.Id == item.Id).RejectionComment);
    }

    [Fact]
    public async Task UploadDocument_OnItemWithoutReviewer_ReturnsWarning_CreatesNoApprovalStep_AndDoesNotSetInReview()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, clientUser, _, _, _, caseEntity, _, itemWithoutReviewer, _) = await SeedScenarioAsync(appDb);

        var docService = CreateIntegratedDocumentService(appDb, docsDb, clientUser, caseEntity);
        var bytes = Encoding.UTF8.GetBytes("bank-statement-bytes");
        await using var stream = new MemoryStream(bytes);

        // Act
        var uploadResult = await docService.UploadAsync(new UploadDocumentCommand(
            caseEntity.Id,
            itemWithoutReviewer.Id,
            "bank-confirmation.pdf",
            "application/pdf",
            bytes.Length,
            stream));

        // Assert upload succeeded with routingWarning
        Assert.True(uploadResult.IsSuccess);
        Assert.Equal(201, uploadResult.StatusCode);
        Assert.NotNull(uploadResult.Value);
        Assert.False(uploadResult.Value!.Routed);
        Assert.Null(uploadResult.Value.ApprovalStepId);
        Assert.Contains("No reviewer is assigned to 'Bank account confirmation'", uploadResult.Value.RoutingWarning);
        Assert.Equal("Missing", uploadResult.Value.ItemStatus);

        // Assert no ApprovalStep created and item status was NOT set to "In review"
        Assert.Empty(appDb.ApprovalSteps);
        var updatedItem = await appDb.OnboardingCaseItems.FindAsync(itemWithoutReviewer.Id);
        Assert.NotNull(updatedItem);
        Assert.Equal("Missing", updatedItem!.Status);
        Assert.NotEqual("In review", updatedItem.Status);

        // Assert Case Details reports unrouted item and warning
        var caseService = new OnboardingCaseService(appDb, new DocumentReader(docsDb));
        var detail = await caseService.GetCaseByIdAsync(caseEntity.Id);
        Assert.NotNull(detail);
        Assert.True(detail!.HasUnroutedDocuments);
        Assert.Contains(detail.RoutingWarnings, w => w.Contains("Bank account confirmation"));

        var detailItem = detail.Items.Single(i => i.Id == itemWithoutReviewer.Id);
        Assert.True(detailItem.IsUploaded);
        Assert.False(detailItem.IsRouted);
        Assert.True(detailItem.IsUnrouted);
        Assert.False(detailItem.HasAssignedReviewer);
        Assert.Equal("No reviewer assigned", detailItem.ReviewerName);
        Assert.Contains("No reviewer is assigned", detailItem.RoutingWarning);
    }

    [Fact]
    public async Task RouteEndpoint_OnItemWithDeactivatedReviewer_ReturnsWarningAndDoesNotRoute()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, _, managerUser, _, _, caseEntity, _, _, itemWithInactiveReviewer) = await SeedScenarioAsync(appDb);

        itemWithInactiveReviewer.UploadedFileName = "tax-cert.pdf";
        await appDb.SaveChangesAsync();

        var routingService = new ApprovalRoutingService(appDb, new DocumentReader(docsDb));
        var controller = new ApprovalsController(routingService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = CreatePrincipal(managerUser.Id, managerUser.FullName, managerUser.Email, AppRoles.OnboardingManager)
                }
            }
        };

        // Act
        var result = await controller.RouteDocumentToReviewer(caseEntity.Id, itemWithInactiveReviewer.Id);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<RouteDocumentResponseDto>(okResult.Value);
        Assert.False(dto.Routed);
        Assert.Null(dto.ApprovalStep);
        Assert.Equal("Missing", dto.Status);
        Assert.Contains("deactivated", dto.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(appDb.ApprovalSteps);
    }

    [Fact]
    public async Task RouteDocument_RecordsAuditEntry_WithCaseActorTimestampAndReviewerDetails()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, _, managerUser, reviewerUser, _, caseEntity, itemWithReviewer, _, _) = await SeedScenarioAsync(appDb);

        itemWithReviewer.UploadedFileName = "business-reg.pdf";
        await appDb.SaveChangesAsync();

        var routingService = new ApprovalRoutingService(appDb, new DocumentReader(docsDb));
        var controller = new ApprovalsController(routingService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = CreatePrincipal(managerUser.Id, managerUser.FullName, managerUser.Email, AppRoles.OnboardingManager)
                }
            }
        };

        // Act
        var beforeUtc = DateTime.UtcNow.AddSeconds(-2);
        var actionResult = await controller.RouteDocumentToReviewer(caseEntity.Id, itemWithReviewer.Id);
        var afterUtc = DateTime.UtcNow.AddSeconds(2);

        // Assert response
        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var response = Assert.IsType<RouteDocumentResponseDto>(okResult.Value);
        Assert.True(response.Routed);
        Assert.Equal("In review", response.Status);
        Assert.NotNull(response.ApprovalStep);
        Assert.Equal(itemWithReviewer.DueDate, response.ApprovalStep!.DueDate);

        // Assert audit log entry
        var audit = await appDb.AuditLogs.SingleOrDefaultAsync(a => a.Action == "Document routed to reviewer");
        Assert.NotNull(audit);
        Assert.Equal(managerUser.Id.ToString(), audit!.ActorId);
        Assert.Equal(managerUser.FullName, audit.ActorName);
        Assert.Equal(managerUser.Email, audit.ActorEmail);
        Assert.Equal(caseEntity.Id, audit.RelatedCaseId);
        Assert.InRange(audit.TimestampUtc, beforeUtc, afterUtc);
        Assert.Contains("Business registration", audit.Details);
        Assert.Contains("v1", audit.Details);
        Assert.Contains(reviewerUser.FullName, audit.Details);
        Assert.Contains("10 Dec 2026", audit.Details);
        Assert.Contains("ONB-0301", audit.Details);

        // Verify Case Details picks up the routing audit activity
        var caseService = new OnboardingCaseService(appDb, new DocumentReader(docsDb));
        var detail = await caseService.GetCaseByIdAsync(caseEntity.Id);
        Assert.NotNull(detail);
        Assert.Contains(detail!.Activities, a => a.Action == "Document routed to reviewer" && a.Actor == managerUser.FullName);
    }

    [Fact]
    public async Task RouteDocument_CalledTwiceForSameDocument_PreventsDuplicatePendingApprovalSteps()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, clientUser, managerUser, _, _, caseEntity, itemWithReviewer, _, _) = await SeedScenarioAsync(appDb);

        // First upload (automatically routes)
        var docService = CreateIntegratedDocumentService(appDb, docsDb, clientUser, caseEntity);
        var bytes = Encoding.UTF8.GetBytes("doc-v1");
        await using var stream = new MemoryStream(bytes);
        var uploadResult = await docService.UploadAsync(new UploadDocumentCommand(
            caseEntity.Id, itemWithReviewer.Id, "reg.pdf", "application/pdf", bytes.Length, stream));
        Assert.True(uploadResult.Value!.Routed);

        // Second manual trigger by manager
        var routingService = new ApprovalRoutingService(appDb, new DocumentReader(docsDb));
        var controller = new ApprovalsController(routingService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = CreatePrincipal(managerUser.Id, managerUser.FullName, managerUser.Email, AppRoles.OnboardingManager)
                }
            }
        };

        // Act
        var secondCall = await controller.RouteDocumentToReviewer(caseEntity.Id, itemWithReviewer.Id);

        // Assert single ApprovalStep and single routing audit entry
        var okResult = Assert.IsType<OkObjectResult>(secondCall.Result);
        var dto = Assert.IsType<RouteDocumentResponseDto>(okResult.Value);
        Assert.True(dto.Routed);
        Assert.True(dto.AlreadyRouted);
        Assert.Single(appDb.ApprovalSteps);
        Assert.Single(appDb.AuditLogs.Where(a => a.Action == "Document routed to reviewer"));
    }

    [Fact]
    public async Task RouteEndpoint_WhenNoDocumentUploaded_Returns400BadRequest()
    {
        // Arrange
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var (_, _, managerUser, _, _, caseEntity, itemWithReviewer, _, _) = await SeedScenarioAsync(appDb);

        var routingService = new ApprovalRoutingService(appDb, new DocumentReader(docsDb));
        var controller = new ApprovalsController(routingService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = CreatePrincipal(managerUser.Id, managerUser.FullName, managerUser.Email, AppRoles.OnboardingManager)
                }
            }
        };

        // Act
        var result = await controller.RouteDocumentToReviewer(caseEntity.Id, itemWithReviewer.Id);

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        var dto = Assert.IsType<RouteDocumentResponseDto>(badRequest.Value);
        Assert.False(dto.Routed);
        Assert.Contains("No document has been uploaded", dto.Warning);
        Assert.Empty(appDb.ApprovalSteps);
    }

    [Theory]
    [InlineData(AppRoles.Client, false)]
    [InlineData(AppRoles.Reviewer, false)]
    [InlineData(AppRoles.OnboardingManager, true)]
    [InlineData(AppRoles.Administrator, true)]
    public void RouteEndpoint_Authorization_EnforcesOnboardingManagerOrAdministrator(string role, bool shouldSucceed)
    {
        var method = typeof(ApprovalsController).GetMethod(nameof(ApprovalsController.RouteDocumentToReviewer));
        Assert.NotNull(method);

        var authorizeAttr = method!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorizeAttr);
        Assert.NotNull(authorizeAttr!.Roles);

        var allowedRoles = authorizeAttr.Roles!
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var requirement = new RolesAuthorizationRequirement(allowedRoles);
        var principal = CreatePrincipal(Guid.NewGuid(), "Test User", "test@onboardflow.com", role);

        // Mirror ASP.NET Core role authorization requirement check (403 when false)
        var isAuthorized = allowedRoles.Any(r => principal.IsInRole(r));
        Assert.Equal(shouldSucceed, isAuthorized);
        Assert.Contains(AppRoles.OnboardingManager, requirement.AllowedRoles);
        Assert.Contains(AppRoles.Administrator, requirement.AllowedRoles);
        Assert.DoesNotContain(AppRoles.Client, requirement.AllowedRoles);
        Assert.DoesNotContain(AppRoles.Reviewer, requirement.AllowedRoles);
    }
}
