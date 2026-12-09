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
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Documents.Application.Abstractions;
using OnboardFlow.Api.Modules.Documents.Application.DTOs;
using OnboardFlow.Api.Modules.Documents.Application.Services;
using OnboardFlow.Api.Modules.Documents.Application.Storage;
using OnboardFlow.Api.Modules.Documents.Application.Validation;
using OnboardFlow.Api.Modules.Documents.Contracts;
using OnboardFlow.Api.Modules.Documents.Infrastructure;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests.Approvals;

public class SequentialApprovalsTests
{
    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = initialUtcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class InMemoryFileStorage : IFileStorage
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

    private sealed class AcceptAllFilesValidator : IFileValidator
    {
        public FileValidationResult Validate(FileUploadInfo file) => FileValidationResult.Success();
    }

    private sealed class StubCurrentUser(Guid userId, string role) : ICurrentUser
    {
        public Guid? UserId => userId;
        public bool IsInRole(string r) => string.Equals(role, r, StringComparison.Ordinal);
    }

    private static AppDbContext CreateAppDb(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static DocumentsDbContext CreateDocumentsDb(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<DocumentsDbContext>()
            .UseInMemoryDatabase(dbName ?? Guid.NewGuid().ToString())
            .Options;
        return new DocumentsDbContext(options);
    }

    private static ClaimsPrincipal CreatePrincipal(User user)
    {
        var claims = new List<Claim>
        {
            new("userId", user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new("sub", user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role),
            new("role", user.Role)
        };

        if (user.ClientOrganisationId.HasValue)
        {
            claims.Add(new Claim("clientOrganisationId", user.ClientOrganisationId.Value.ToString()));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private static DocumentService CreateDocumentService(
        AppDbContext appDb,
        DocumentsDbContext docsDb,
        User clientUser,
        TimeProvider timeProvider,
        InMemoryFileStorage? storage = null)
    {
        var httpContextAccessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = CreatePrincipal(clientUser) }
        };

        var documentReader = new DocumentReader(docsDb);
        var routingService = new ApprovalRoutingService(appDb, documentReader, timeProvider);
        var router = new DocumentApprovalRouterAdapter(routingService, httpContextAccessor);

        return new DocumentService(
            docsDb,
            storage ?? new InMemoryFileStorage(),
            new AcceptAllFilesValidator(),
            new CaseAccessAdapter(appDb),
            new StubCurrentUser(clientUser.Id, AppRoles.Client),
            new AuditWriterAdapter(appDb, httpContextAccessor),
            NullLogger<DocumentService>.Instance,
            router);
    }

    private static ApprovalStepsController CreateApprovalStepsController(
        AppDbContext appDb,
        User actingUser,
        TimeProvider timeProvider)
    {
        var service = new ApprovalService(appDb, timeProvider);
        return new ApprovalStepsController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CreatePrincipal(actingUser) }
            }
        };
    }

    private static ApprovalsController CreateApprovalsController(
        AppDbContext appDb,
        DocumentsDbContext docsDb,
        User actingUser,
        TimeProvider timeProvider)
    {
        var documentReader = new DocumentReader(docsDb);
        var routingService = new ApprovalRoutingService(appDb, documentReader, timeProvider);
        var queueService = new ReviewerQueueService(appDb, documentReader, timeProvider);
        var decisionService = new ApprovalDecisionService(appDb, timeProvider: timeProvider);

        return new ApprovalsController(routingService, queueService, decisionService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CreatePrincipal(actingUser) }
            }
        };
    }

    private static async Task<(
        User ClientUser,
        User Reviewer1,
        User Reviewer2,
        User Reviewer3,
        OnboardingCase CaseEntity,
        OnboardingCaseItem PrimaryItem,
        OnboardingCaseItem SecondRequiredItem)> SeedThreeStepScenarioAsync(
        AppDbContext appDb,
        bool secondRequiredAlreadyApproved = false)
    {
        var org = new ClientOrganisation
        {
            Id = Guid.NewGuid(),
            Name = "Nordic Marine Ltd",
            Category = "Enterprise",
            ContactName = "Elena Alvarez",
            ContactEmail = "elena@nordicmarine.com"
        };

        var template = new ChecklistTemplate
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise onboarding",
            Version = "v3"
        };

        var clientType = new ClientType
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise",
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

        var secondTemplateItem = new ChecklistItem
        {
            Id = Guid.NewGuid(),
            ChecklistTemplateId = template.Id,
            DocumentName = "Tax Clearance Certificate",
            IsRequired = true,
            OrderIndex = 2
        };

        var clientUser = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Elena Alvarez",
            Email = "elena@nordicmarine.com",
            Role = AppRoles.Client,
            ClientOrganisationId = org.Id,
            IsActive = true
        };

        var managerUser = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Maya Chen",
            Email = "maya@onboardflow.com",
            Role = AppRoles.OnboardingManager,
            IsActive = true
        };

        var reviewer1 = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Amara Silva",
            Email = "amara.legal@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var reviewer2 = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Kasun Perera",
            Email = "kasun.finance@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };

        var reviewer3 = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Rowan Ellis",
            Email = "rowan.final@onboardflow.com",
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
        var primaryItem = new OnboardingCaseItem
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

        var secondRequiredItem = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseId,
            ChecklistItemId = secondTemplateItem.Id,
            DocumentName = secondTemplateItem.DocumentName,
            IsRequired = true,
            OrderIndex = 2,
            Status = secondRequiredAlreadyApproved ? OnboardingItemStatuses.Approved : OnboardingItemStatuses.Missing,
            AssignedReviewerId = reviewer2.Id,
            ReviewerName = reviewer2.FullName,
            DueDate = FixedNowUtc.UtcDateTime.Date.AddDays(10)
        };

        var onboardingCase = new OnboardingCase
        {
            Id = caseId,
            ReferenceCode = "ONB-3201",
            ClientOrganisationId = org.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = managerUser.Id,
            TargetCompletionDate = FixedNowUtc.UtcDateTime.Date.AddDays(14),
            Status = "In review",
            Items = new List<OnboardingCaseItem> { primaryItem, secondRequiredItem }
        };

        appDb.ClientOrganisations.Add(org);
        appDb.ChecklistTemplates.Add(template);
        appDb.ClientTypes.Add(clientType);
        appDb.ChecklistItems.AddRange(templateItem, secondTemplateItem);
        appDb.ChecklistItemApprovalSteps.AddRange(templateSteps);
        appDb.Users.AddRange(clientUser, managerUser, reviewer1, reviewer2, reviewer3);
        appDb.OnboardingCases.Add(onboardingCase);
        await appDb.SaveChangesAsync();

        return (clientUser, reviewer1, reviewer2, reviewer3, onboardingCase, primaryItem, secondRequiredItem);
    }

    private static async Task<UploadDocumentResponseDto> UploadVersionAsync(
        DocumentService docService,
        Guid caseId,
        Guid itemId,
        string fileName,
        string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        await using var stream = new MemoryStream(bytes);
        var result = await docService.UploadAsync(new UploadDocumentCommand(
            caseId,
            itemId,
            fileName,
            "application/pdf",
            bytes.Length,
            stream));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        return result.Value!;
    }

    [Fact]
    public async Task Scenario1_UploadAndRoute_ThreeStepWorkflow_CreatesOnlyStep1AndHidesFromReviewer2()
    {
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var clock = new MutableTimeProvider(FixedNowUtc);

        var (clientUser, reviewer1, reviewer2, _, caseEntity, primaryItem, _) =
            await SeedThreeStepScenarioAsync(appDb);

        var docService = CreateDocumentService(appDb, docsDb, clientUser, clock);
        var upload = await UploadVersionAsync(docService, caseEntity.Id, primaryItem.Id, "agreement-v1.pdf", "v1-pdf");

        Assert.True(upload.Routed);
        Assert.Equal(OnboardingItemStatuses.InReview, upload.ItemStatus);
        Assert.NotNull(upload.ApprovalStepId);

        // Only Step 1 created; Steps 2 and 3 do not exist yet.
        var allSteps = await appDb.ApprovalSteps.Where(s => s.CaseChecklistItemId == primaryItem.Id).ToListAsync();
        var step1 = Assert.Single(allSteps);
        Assert.Equal(1, step1.SequenceOrder);
        Assert.Equal(3, step1.TotalSteps);
        Assert.Equal("Legal review", step1.StepName);
        Assert.Equal(reviewer1.Id, step1.ReviewerId);
        Assert.Equal(ApprovalStepStatus.Pending, step1.Status);
        Assert.Equal(FixedNowUtc.UtcDateTime.AddDays(2), step1.DueDate);

        // Reviewer 1 sees Step 1 with sequential metadata & NextStepName.
        var r1QueueController = CreateApprovalsController(appDb, docsDb, reviewer1, clock);
        var r1QueueOk = Assert.IsType<OkObjectResult>((await r1QueueController.GetMyQueue()).Result);
        var r1Queue = Assert.IsType<ReviewerQueueResponseDto>(r1QueueOk.Value);
        var queueItem = Assert.Single(r1Queue.Items);
        Assert.Equal("Legal review", queueItem.StepName);
        Assert.Equal(3, queueItem.TotalSteps);

        var detailOk = Assert.IsType<OkObjectResult>((await r1QueueController.GetMyQueueItem(step1.Id)).Result);
        var detail = Assert.IsType<ReviewTaskDetailDto>(detailOk.Value);
        Assert.Equal(1, detail.StepNumber);
        Assert.Equal(3, detail.TotalSteps);
        Assert.Equal("Legal review", detail.StepName);
        Assert.Equal("Finance review", detail.NextStepName);

        // Reviewer 2 cannot see or act on Step 1.
        var r2QueueController = CreateApprovalsController(appDb, docsDb, reviewer2, clock);
        var r2QueueOk = Assert.IsType<OkObjectResult>((await r2QueueController.GetMyQueue()).Result);
        var r2Queue = Assert.IsType<ReviewerQueueResponseDto>(r2QueueOk.Value);
        Assert.Empty(r2Queue.Items);

        var r2DetailResult = Assert.IsType<ObjectResult>((await r2QueueController.GetMyQueueItem(step1.Id)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, r2DetailResult.StatusCode);

        var r2StepsController = CreateApprovalStepsController(appDb, reviewer2, clock);
        var r2ApproveResult = Assert.IsType<ObjectResult>((await r2StepsController.ApproveStep(step1.Id)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, r2ApproveResult.StatusCode);

        var routingAudit = await appDb.AuditLogs
            .Where(a => a.Action == "Document routed to reviewer" && a.TargetId == step1.Id.ToString())
            .FirstOrDefaultAsync();
        Assert.NotNull(routingAudit);
        Assert.Contains("Legal review", routingAudit!.Details);
        Assert.Contains("Step 1 of 3", routingAudit.Details);
    }

    [Fact]
    public async Task Scenario2_ApproveStep1_MarksStep1Approved_KeepsInReview_AndCreatesStep2ForReviewer2()
    {
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var clock = new MutableTimeProvider(FixedNowUtc);

        var (clientUser, reviewer1, reviewer2, _, caseEntity, primaryItem, _) =
            await SeedThreeStepScenarioAsync(appDb);

        var docService = CreateDocumentService(appDb, docsDb, clientUser, clock);
        var upload = await UploadVersionAsync(docService, caseEntity.Id, primaryItem.Id, "agreement-v1.pdf", "v1-pdf");
        var step1Id = upload.ApprovalStepId!.Value;

        clock.CurrentUtcNow = FixedNowUtc.AddHours(3);
        var r1Controller = CreateApprovalStepsController(appDb, reviewer1, clock);
        var approveResult = await r1Controller.ApproveStep(step1Id, new ApproveStepRequestDto { Comment = "Legal checks passed." });

        var ok = Assert.IsType<OkObjectResult>(approveResult.Result);
        var payload = Assert.IsType<ApproveStepResponseDto>(ok.Value);
        Assert.Equal(OnboardingItemStatuses.InReview, payload.ItemStatus);
        Assert.Equal(OnboardingItemStatuses.InReview, payload.ChecklistItemStatus);
        Assert.False(payload.IsFinalApproval);
        Assert.False(payload.CaseCompleted);
        Assert.NotNull(payload.NextStep);
        Assert.Equal(2, payload.NextStep!.StepNumber);
        Assert.Equal(3, payload.NextStep.TotalSteps);
        Assert.Equal("Finance review", payload.NextStep.StepName);
        Assert.Equal(reviewer2.FullName, payload.NextStep.ReviewerName);
        Assert.Equal(clock.CurrentUtcNow.UtcDateTime.AddDays(3), payload.NextStep.DueDate);

        // Verify Step 1 Approved, Step 2 Pending, no Step 3 yet.
        var steps = await appDb.ApprovalSteps
            .Where(s => s.CaseChecklistItemId == primaryItem.Id)
            .OrderBy(s => s.SequenceOrder)
            .ToListAsync();
        Assert.Equal(2, steps.Count);
        Assert.Equal(ApprovalStepStatus.Approved, steps[0].Status);
        Assert.Equal(ApprovalStepStatus.Pending, steps[1].Status);
        Assert.Equal(reviewer2.Id, steps[1].ReviewerId);
        Assert.Equal("Finance review", steps[1].StepName);

        var action = await appDb.ApprovalActions.SingleAsync(a => a.ApprovalStepId == step1Id);
        Assert.Equal(ApprovalActionDecision.Approved, action.Decision);
        Assert.Equal(reviewer1.Id, action.DecidedByUserId);
        Assert.Equal("Legal checks passed.", action.Comment);

        var r2QueueController = CreateApprovalsController(appDb, docsDb, reviewer2, clock);
        var r2DetailOk = Assert.IsType<OkObjectResult>((await r2QueueController.GetMyQueueItem(steps[1].Id)).Result);
        var r2Detail = Assert.IsType<ReviewTaskDetailDto>(r2DetailOk.Value);
        Assert.Equal(2, r2Detail.StepNumber);
        Assert.Equal(3, r2Detail.TotalSteps);
        Assert.Equal("Finance review", r2Detail.StepName);
        Assert.Equal("Final approval", r2Detail.NextStepName);
    }

    [Fact]
    public async Task Scenario3_ApproveStep2AndStep3_LastStepSetsApproved_AndCompletesCaseWhenAllRequiredApproved()
    {
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var clock = new MutableTimeProvider(FixedNowUtc);

        var (clientUser, reviewer1, reviewer2, reviewer3, caseEntity, primaryItem, _) =
            await SeedThreeStepScenarioAsync(appDb, secondRequiredAlreadyApproved: true);

        var docService = CreateDocumentService(appDb, docsDb, clientUser, clock);
        var upload = await UploadVersionAsync(docService, caseEntity.Id, primaryItem.Id, "agreement-v1.pdf", "v1-pdf");

        var r1Approve = await CreateApprovalStepsController(appDb, reviewer1, clock).ApproveStep(upload.ApprovalStepId!.Value);
        var step2Id = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(r1Approve.Result).Value).NextStep!.ApprovalStepId;

        clock.CurrentUtcNow = FixedNowUtc.AddDays(1);
        var r2Approve = await CreateApprovalStepsController(appDb, reviewer2, clock).ApproveStep(step2Id);
        var r2Payload = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(r2Approve.Result).Value);
        Assert.False(r2Payload.IsFinalApproval);
        Assert.Equal(3, r2Payload.NextStep!.StepNumber);
        Assert.Equal("Final approval", r2Payload.NextStep.StepName);
        var step3Id = r2Payload.NextStep.ApprovalStepId;

        // Verify Reviewer 3 detail shows Step 3 of 3 and NextStepName == null on last step.
        var r3QueueOk = Assert.IsType<OkObjectResult>(
            (await CreateApprovalsController(appDb, docsDb, reviewer3, clock).GetMyQueueItem(step3Id)).Result);
        var r3Detail = Assert.IsType<ReviewTaskDetailDto>(r3QueueOk.Value);
        Assert.Equal(3, r3Detail.StepNumber);
        Assert.Equal(3, r3Detail.TotalSteps);
        Assert.Equal("Final approval", r3Detail.StepName);
        Assert.Null(r3Detail.NextStepName);

        clock.CurrentUtcNow = FixedNowUtc.AddDays(2);
        var r3Approve = await CreateApprovalStepsController(appDb, reviewer3, clock).ApproveStep(step3Id, new ApproveStepRequestDto { Comment = "Final sign-off." });
        var finalPayload = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(r3Approve.Result).Value);

        Assert.Equal(OnboardingItemStatuses.Approved, finalPayload.ItemStatus);
        Assert.Equal(OnboardingItemStatuses.Approved, finalPayload.ChecklistItemStatus);
        Assert.True(finalPayload.IsFinalApproval);
        Assert.True(finalPayload.CaseCompleted);
        Assert.Equal(100, finalPayload.CaseCompletionPercentage);
        Assert.Null(finalPayload.NextStep);

        var updatedItem = await appDb.OnboardingCaseItems.SingleAsync(i => i.Id == primaryItem.Id);
        Assert.Equal(OnboardingItemStatuses.Approved, updatedItem.Status);

        var updatedCase = await appDb.OnboardingCases.SingleAsync(c => c.Id == caseEntity.Id);
        Assert.Equal("Completed", updatedCase.Status);

        var finalAudit = await appDb.AuditLogs.SingleAsync(a => a.TargetId == step3Id.ToString() && a.Action == "Document approved — final step");
        Assert.Contains("Approved", finalAudit.Details);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Scenario4_RejectStep_WithoutReason_Returns400AndCommitsNothing(string? blankReason)
    {
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var clock = new MutableTimeProvider(FixedNowUtc);

        var (clientUser, reviewer1, reviewer2, _, caseEntity, primaryItem, _) =
            await SeedThreeStepScenarioAsync(appDb);

        var docService = CreateDocumentService(appDb, docsDb, clientUser, clock);
        var upload = await UploadVersionAsync(docService, caseEntity.Id, primaryItem.Id, "agreement-v1.pdf", "v1-pdf");
        var step1Id = upload.ApprovalStepId!.Value;

        // Blank rejection at Step 1 fails validation.
        var step1Reject = await CreateApprovalsController(appDb, docsDb, reviewer1, clock)
            .RejectApprovalStep(step1Id, new RejectApprovalStepRequestDto { Reason = blankReason });
        Assert.IsType<BadRequestObjectResult>(step1Reject.Result);

        Assert.Equal(ApprovalStepStatus.Pending, (await appDb.ApprovalSteps.SingleAsync(s => s.Id == step1Id)).Status);
        Assert.Empty(appDb.ApprovalActions);

        // Advance to Step 2 and verify blank rejection fails there as well.
        var approveStep1 = await CreateApprovalStepsController(appDb, reviewer1, clock).ApproveStep(step1Id);
        var step2Id = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(approveStep1.Result).Value).NextStep!.ApprovalStepId;

        var auditCountBefore = await appDb.AuditLogs.CountAsync();
        var step2Reject = await CreateApprovalsController(appDb, docsDb, reviewer2, clock)
            .RejectApprovalStep(step2Id, new RejectApprovalStepRequestDto { Reason = blankReason });
        Assert.IsType<BadRequestObjectResult>(step2Reject.Result);

        Assert.Equal(ApprovalStepStatus.Pending, (await appDb.ApprovalSteps.SingleAsync(s => s.Id == step2Id)).Status);
        Assert.Equal(OnboardingItemStatuses.InReview, (await appDb.OnboardingCaseItems.SingleAsync(i => i.Id == primaryItem.Id)).Status);
        Assert.Equal(auditCountBefore, await appDb.AuditLogs.CountAsync());
        Assert.Equal(1, await appDb.ApprovalActions.CountAsync()); // Only Step 1's approval action
    }

    [Fact]
    public async Task Scenario5_RejectStep_WithReason_StopsChainAndSetsNeedsCorrection()
    {
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var clock = new MutableTimeProvider(FixedNowUtc);

        var (clientUser, reviewer1, reviewer2, _, caseEntity, primaryItem, _) =
            await SeedThreeStepScenarioAsync(appDb);

        var docService = CreateDocumentService(appDb, docsDb, clientUser, clock);
        var upload = await UploadVersionAsync(docService, caseEntity.Id, primaryItem.Id, "agreement-v1.pdf", "v1-pdf");

        var r1Approve = await CreateApprovalStepsController(appDb, reviewer1, clock).ApproveStep(upload.ApprovalStepId!.Value);
        var step2Id = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(r1Approve.Result).Value).NextStep!.ApprovalStepId;

        clock.CurrentUtcNow = FixedNowUtc.AddHours(6);
        const string rejectReason = "Fee schedule does not match approved pricing tier.";
        var r2Reject = await CreateApprovalsController(appDb, docsDb, reviewer2, clock)
            .RejectApprovalStep(step2Id, new RejectApprovalStepRequestDto
            {
                Reason = rejectReason,
                Comment = "Update Appendix B before resubmitting."
            });

        var ok = Assert.IsType<OkObjectResult>(r2Reject.Result);
        var payload = Assert.IsType<RejectApprovalStepResponseDto>(ok.Value);
        Assert.Equal(OnboardingItemStatuses.NeedsCorrection, payload.ItemStatus);
        Assert.Equal(OnboardingItemStatuses.NeedsCorrection, payload.ChecklistItemStatus);
        Assert.Equal(2, payload.StoppedAtStep);
        Assert.Equal(rejectReason, payload.Reason);

        var allSteps = await appDb.ApprovalSteps
            .Where(s => s.CaseChecklistItemId == primaryItem.Id)
            .OrderBy(s => s.SequenceOrder)
            .ToListAsync();
        Assert.Equal(2, allSteps.Count); // Step 3 was never created
        Assert.Equal(ApprovalStepStatus.Rejected, allSteps[1].Status);

        var savedItem = await appDb.OnboardingCaseItems.SingleAsync(i => i.Id == primaryItem.Id);
        Assert.Equal(OnboardingItemStatuses.NeedsCorrection, savedItem.Status);

        var rejectAction = await appDb.ApprovalActions.SingleAsync(a => a.ApprovalStepId == step2Id);
        Assert.Equal(ApprovalActionDecision.Rejected, rejectAction.Decision);
        Assert.Contains(rejectReason, rejectAction.Comment);

        var rejectAudit = await appDb.AuditLogs.SingleAsync(a => a.Action == "Document rejected" && a.TargetId == step2Id.ToString());
        Assert.Contains(rejectReason, rejectAudit.Details);
    }

    [Fact]
    public async Task Scenario6_DuplicateOrStaleDecision_AndConcurrentDecisions_Return409Conflict()
    {
        var dbName = Guid.NewGuid().ToString();
        Guid step1Id;
        User reviewer1;

        await using (var seedAppDb = CreateAppDb(dbName))
        await using (var docsDb = CreateDocumentsDb())
        {
            var clock = new MutableTimeProvider(FixedNowUtc);
            var seeded = await SeedThreeStepScenarioAsync(seedAppDb);
            reviewer1 = seeded.Reviewer1;
            var docService = CreateDocumentService(seedAppDb, docsDb, seeded.ClientUser, clock);
            var upload = await UploadVersionAsync(docService, seeded.CaseEntity.Id, seeded.PrimaryItem.Id, "agreement-v1.pdf", "v1-pdf");
            step1Id = upload.ApprovalStepId!.Value;
        }

        // Concurrent Approve + Reject against same step: only one wins, the other gets 409 Conflict.
        await using (var db1 = CreateAppDb(dbName))
        await using (var db2 = CreateAppDb(dbName))
        {
            var clock = new MutableTimeProvider(FixedNowUtc.AddMinutes(5));
            var approvalService = new ApprovalService(db1, clock);
            var decisionService = new ApprovalDecisionService(db2, timeProvider: clock);

            var approveTask = approvalService.ApproveStepAsync(new ApproveStepCommand(step1Id, reviewer1.Id, "Approve"));
            var rejectTask = decisionService.RejectStepAsync(
                step1Id,
                reviewer1.Id,
                reviewer1.FullName,
                reviewer1.Email,
                reviewer1.Role,
                new RejectApprovalStepRequestDto { Reason = "Reject" });

            await Task.WhenAll(approveTask, rejectTask);

            var approveResult = await approveTask;
            var rejectResult = await rejectTask;
            var approvedWon = approveResult.Outcome == ApproveStepOutcome.Approved;
            var rejectedWon = rejectResult.Outcome == ApprovalDecisionOutcome.Succeeded;

            Assert.True(approvedWon ^ rejectedWon);
            if (approvedWon)
            {
                Assert.Equal(ApprovalDecisionOutcome.Conflict, rejectResult.Outcome);
            }
            else
            {
                Assert.Equal(ApproveStepOutcome.Conflict, approveResult.Outcome);
            }
        }

        // Stale follow-up requests against already-decided step return 409 Conflict.
        await using var checkDb = CreateAppDb(dbName);
        await using var dummyDocsDb = CreateDocumentsDb();
        var checkClock = new MutableTimeProvider(FixedNowUtc.AddMinutes(10));

        var duplicateApprove = await CreateApprovalStepsController(checkDb, reviewer1, checkClock).ApproveStep(step1Id);
        Assert.IsType<ConflictObjectResult>(duplicateApprove.Result);

        var staleReject = await CreateApprovalsController(checkDb, dummyDocsDb, reviewer1, checkClock)
            .RejectApprovalStep(step1Id, new RejectApprovalStepRequestDto { Reason = "Late rejection" });
        Assert.IsType<ConflictObjectResult>(staleReject.Result);
    }

    [Fact]
    public async Task Scenario7_ResubmittingRejectedDocument_CreatesNewVersionAndRestartsAtStep1PreservingHistory()
    {
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var clock = new MutableTimeProvider(FixedNowUtc);

        var (clientUser, reviewer1, reviewer2, reviewer3, caseEntity, primaryItem, _) =
            await SeedThreeStepScenarioAsync(appDb);

        var docService = CreateDocumentService(appDb, docsDb, clientUser, clock);

        // Upload v1 -> Step 1 Legal approves -> Step 2 Finance rejects
        var v1Upload = await UploadVersionAsync(docService, caseEntity.Id, primaryItem.Id, "agreement-v1.pdf", "v1-content");
        var v1Step1Id = v1Upload.ApprovalStepId!.Value;

        var r1ApproveV1 = await CreateApprovalStepsController(appDb, reviewer1, clock).ApproveStep(v1Step1Id);
        var v1Step2Id = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(r1ApproveV1.Result).Value).NextStep!.ApprovalStepId;

        clock.CurrentUtcNow = FixedNowUtc.AddHours(2);
        await CreateApprovalsController(appDb, docsDb, reviewer2, clock)
            .RejectApprovalStep(v1Step2Id, new RejectApprovalStepRequestDto { Reason = "Missing CFO signature" });

        // Client resubmits corrected v2
        clock.CurrentUtcNow = FixedNowUtc.AddHours(5);
        var v2Upload = await UploadVersionAsync(docService, caseEntity.Id, primaryItem.Id, "agreement-v2.pdf", "v2-corrected");
        Assert.Equal(2, v2Upload.VersionNumber);
        Assert.True(v2Upload.Routed);
        Assert.Equal(OnboardingItemStatuses.InReview, v2Upload.ItemStatus);
        var v2Step1Id = v2Upload.ApprovalStepId!.Value;
        Assert.NotEqual(v1Step1Id, v2Step1Id);

        // Verify both document versions are retained.
        var versions = await docsDb.DocumentVersions
            .Where(v => v.DocumentId == v1Upload.DocumentId)
            .OrderBy(v => v.VersionNumber)
            .ToListAsync();
        Assert.Equal(2, versions.Count);
        Assert.Equal("agreement-v1.pdf", versions[0].OriginalFileName);
        Assert.Equal("agreement-v2.pdf", versions[1].OriginalFileName);

        // Verify v1 steps & actions remain intact while v2 starts at Step 1 for Legal reviewer.
        var v1Step1AfterResubmit = await appDb.ApprovalSteps.SingleAsync(s => s.Id == v1Step1Id);
        var v1Step2AfterResubmit = await appDb.ApprovalSteps.SingleAsync(s => s.Id == v1Step2Id);
        var v2Step1 = await appDb.ApprovalSteps.SingleAsync(s => s.Id == v2Step1Id);

        Assert.Equal(ApprovalStepStatus.Approved, v1Step1AfterResubmit.Status);
        Assert.Equal(ApprovalStepStatus.Rejected, v1Step2AfterResubmit.Status);
        Assert.Equal(1, v2Step1.SequenceOrder);
        Assert.Equal(3, v2Step1.TotalSteps);
        Assert.Equal("Legal review", v2Step1.StepName);
        Assert.Equal(reviewer1.Id, v2Step1.ReviewerId);
        Assert.Equal(ApprovalStepStatus.Pending, v2Step1.Status);
        Assert.Equal(2, v2Step1.DocumentVersionNumber);
        Assert.Equal(versions[1].Id, v2Step1.DocumentVersionId);

        // Verify v2 completes full 3-step chain cleanly without touching v1 actions.
        var v2Step2Id = Assert.IsType<ApproveStepResponseDto>(
            Assert.IsType<OkObjectResult>((await CreateApprovalStepsController(appDb, reviewer1, clock).ApproveStep(v2Step1Id)).Result).Value).NextStep!.ApprovalStepId;
        var v2Step3Id = Assert.IsType<ApproveStepResponseDto>(
            Assert.IsType<OkObjectResult>((await CreateApprovalStepsController(appDb, reviewer2, clock).ApproveStep(v2Step2Id)).Result).Value).NextStep!.ApprovalStepId;
        var v2Final = Assert.IsType<ApproveStepResponseDto>(
            Assert.IsType<OkObjectResult>((await CreateApprovalStepsController(appDb, reviewer3, clock).ApproveStep(v2Step3Id)).Result).Value);

        Assert.True(v2Final.IsFinalApproval);
        Assert.Equal(OnboardingItemStatuses.Approved, v2Final.ItemStatus);
        Assert.Equal(5, await appDb.ApprovalActions.CountAsync()); // 2 on v1 + 3 on v2
    }

    [Fact]
    public void SequentialEndpoints_EnforceReviewerRoleAndRoutes()
    {
        var approveMethod = typeof(ApprovalStepsController).GetMethod(nameof(ApprovalStepsController.ApproveStep));
        Assert.NotNull(approveMethod);
        var approveAuth = approveMethod!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(approveAuth);
        Assert.Equal(AppRoles.Reviewer, approveAuth!.Roles);
        var approveRoutes = approveMethod.GetCustomAttributes<HttpPostAttribute>().Select(a => a.Template).ToArray();
        Assert.Contains("api/approvals/{stepId:guid}/approve", approveRoutes);

        var rejectMethod = typeof(ApprovalsController).GetMethod(nameof(ApprovalsController.RejectApprovalStep));
        Assert.NotNull(rejectMethod);
        var rejectAuth = rejectMethod!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(rejectAuth);
        Assert.Equal(AppRoles.Reviewer, rejectAuth!.Roles);
        var rejectRoutes = rejectMethod.GetCustomAttributes<HttpPostAttribute>().Select(a => a.Template).ToArray();
        Assert.Contains("api/approvals/{approvalStepId:guid}/reject", rejectRoutes);
    }

    [Fact]
    public async Task Scenario8_TemplateEditedMidReview_PinnedSnapshotPreservesNextStepsAndQueueHints()
    {
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var clock = new MutableTimeProvider(FixedNowUtc);

        var (clientUser, reviewer1, reviewer2, reviewer3, caseEntity, primaryItem, _) =
            await SeedThreeStepScenarioAsync(appDb);

        var docService = CreateDocumentService(appDb, docsDb, clientUser, clock);
        var v1Upload = await UploadVersionAsync(docService, caseEntity.Id, primaryItem.Id, "agreement-v1.pdf", "v1-bytes");
        var step1Id = v1Upload.ApprovalStepId!.Value;

        // Verify snapshot run, 3 pinned snapshot steps, and only 1 runtime ApprovalStep were persisted at routing time.
        var run = await appDb.ApprovalWorkflowRuns
            .Include(r => r.SnapshotSteps)
            .Include(r => r.Steps)
            .SingleAsync();
        Assert.Equal(3, run.TotalSteps);
        Assert.Equal(3, run.SnapshotSteps.Count);
        Assert.Single(run.Steps);

        var step1Entity = await appDb.ApprovalSteps.SingleAsync(s => s.Id == step1Id);
        Assert.Equal(run.Id, step1Entity.ApprovalWorkflowRunId);

        // Admin edits the live template mid-review: removes Steps 2 & 3 and renames Step 1.
        var liveTemplateSteps = await appDb.ChecklistItemApprovalSteps
            .Where(s => s.ChecklistItemId == primaryItem.ChecklistItemId)
            .OrderBy(s => s.SequenceOrder)
            .ToListAsync();
        appDb.ChecklistItemApprovalSteps.RemoveRange(liveTemplateSteps.Skip(1));
        liveTemplateSteps[0].StepName = "Single quick check";
        await appDb.SaveChangesAsync();

        // Reviewer 1's queue and task detail must still reflect the pinned 3-step snapshot, not the edited live template.
        var r1Controller = CreateApprovalsController(appDb, docsDb, reviewer1, clock);
        var r1QueueResult = await r1Controller.GetMyQueue();
        var r1Queue = Assert.IsType<ReviewerQueueResponseDto>(Assert.IsType<OkObjectResult>(r1QueueResult.Result).Value);
        var r1Item = Assert.Single(r1Queue.Items);
        Assert.Equal(1, r1Item.SequenceOrder);
        Assert.Equal(3, r1Item.TotalSteps);
        Assert.Equal("Legal review", r1Item.StepName);

        var r1Detail = Assert.IsType<ReviewTaskDetailDto>(
            Assert.IsType<OkObjectResult>((await r1Controller.GetMyQueueItem(step1Id)).Result).Value);
        Assert.Equal(1, r1Detail.StepNumber);
        Assert.Equal(3, r1Detail.TotalSteps);
        Assert.Equal("Legal review", r1Detail.StepName);
        Assert.Equal("Finance review", r1Detail.NextStepName);

        // Approving Step 1 must NOT finalize; it must promote to pinned Step 2 (Finance review).
        clock.CurrentUtcNow = FixedNowUtc.AddHours(1);
        var r1Approve = await CreateApprovalStepsController(appDb, reviewer1, clock).ApproveStep(step1Id);
        var r1Dto = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(r1Approve.Result).Value);
        Assert.False(r1Dto.IsFinalApproval);
        Assert.Equal(OnboardingItemStatuses.InReview, r1Dto.ItemStatus);
        Assert.NotNull(r1Dto.NextStep);
        Assert.Equal(2, r1Dto.NextStep!.StepNumber);
        Assert.Equal(3, r1Dto.NextStep.TotalSteps);
        Assert.Equal("Finance review", r1Dto.NextStep.StepName);
        Assert.Equal(reviewer2.Id, r1Dto.NextStep.ReviewerId);

        // Reviewer 2's queue and task detail reflect Step 2 of 3 with next step "Final approval".
        var r2Controller = CreateApprovalsController(appDb, docsDb, reviewer2, clock);
        var r2QueueResult = await r2Controller.GetMyQueue();
        var r2Queue = Assert.IsType<ReviewerQueueResponseDto>(Assert.IsType<OkObjectResult>(r2QueueResult.Result).Value);
        var r2Item = Assert.Single(r2Queue.Items);
        Assert.Equal(2, r2Item.SequenceOrder);
        Assert.Equal(3, r2Item.TotalSteps);
        Assert.Equal("Finance review", r2Item.StepName);

        var r2Detail = Assert.IsType<ReviewTaskDetailDto>(
            Assert.IsType<OkObjectResult>((await r2Controller.GetMyQueueItem(r1Dto.NextStep.ApprovalStepId)).Result).Value);
        Assert.Equal(2, r2Detail.StepNumber);
        Assert.Equal(3, r2Detail.TotalSteps);
        Assert.Equal("Finance review", r2Detail.StepName);
        Assert.Equal("Final approval", r2Detail.NextStepName);

        // Approving Step 2 promotes to pinned Step 3; approving Step 3 finalizes the document.
        clock.CurrentUtcNow = FixedNowUtc.AddHours(2);
        var r2Approve = await CreateApprovalStepsController(appDb, reviewer2, clock).ApproveStep(r1Dto.NextStep.ApprovalStepId);
        var r2Dto = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(r2Approve.Result).Value);
        Assert.False(r2Dto.IsFinalApproval);
        Assert.NotNull(r2Dto.NextStep);
        Assert.Equal(3, r2Dto.NextStep!.StepNumber);
        Assert.Equal("Final approval", r2Dto.NextStep.StepName);
        Assert.Equal(reviewer3.Id, r2Dto.NextStep.ReviewerId);

        clock.CurrentUtcNow = FixedNowUtc.AddHours(3);
        var r3Approve = await CreateApprovalStepsController(appDb, reviewer3, clock).ApproveStep(r2Dto.NextStep.ApprovalStepId);
        var r3Dto = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(r3Approve.Result).Value);
        Assert.True(r3Dto.IsFinalApproval);
        Assert.Equal(OnboardingItemStatuses.Approved, r3Dto.ItemStatus);
    }

    [Fact]
    public async Task Scenario9_RetryRoutingAfterStep1Approved_ReturnsExistingStep2WithoutDuplicateStep1()
    {
        await using var appDb = CreateAppDb();
        await using var docsDb = CreateDocumentsDb();
        var clock = new MutableTimeProvider(FixedNowUtc);

        var (clientUser, reviewer1, reviewer2, reviewer3, caseEntity, primaryItem, _) =
            await SeedThreeStepScenarioAsync(appDb);

        var docService = CreateDocumentService(appDb, docsDb, clientUser, clock);
        var upload = await UploadVersionAsync(docService, caseEntity.Id, primaryItem.Id, "agreement-v1.pdf", "v1-bytes");
        var version = await docsDb.DocumentVersions.SingleAsync(v => v.DocumentId == upload.DocumentId);
        var step1Id = upload.ApprovalStepId!.Value;

        // Approve Step 1 -> Step 2 is now Pending.
        var r1Approve = await CreateApprovalStepsController(appDb, reviewer1, clock).ApproveStep(step1Id);
        var step2Id = Assert.IsType<ApproveStepResponseDto>(Assert.IsType<OkObjectResult>(r1Approve.Result).Value).NextStep!.ApprovalStepId;

        // Retry routing on the exact same document version after promotion.
        var routingService = new ApprovalRoutingService(appDb, new DocumentReader(docsDb), clock);
        var retry = await routingService.RouteDocumentToReviewerAsync(
            new RouteDocumentCommand(
                CaseId: caseEntity.Id,
                ChecklistItemId: primaryItem.Id,
                DocumentId: upload.DocumentId,
                DocumentVersionId: version.Id,
                DocumentVersionNumber: 1,
                ActorId: clientUser.Id,
                ActorName: clientUser.FullName,
                ActorRole: AppRoles.Client));

        Assert.True(retry.Routed);
        Assert.True(retry.AlreadyRouted);
        Assert.NotNull(retry.ApprovalStep);
        Assert.Equal(step2Id, retry.ApprovalStep!.Id);
        Assert.Equal(2, retry.ApprovalStep.SequenceOrder);
        Assert.Equal(reviewer2.Id, retry.ApprovalStep.ReviewerId);
        Assert.Equal(2, await appDb.ApprovalSteps.CountAsync()); // Step 1 (Approved) + Step 2 (Pending); no duplicate Step 1!
        Assert.Equal(1, await appDb.ApprovalWorkflowRuns.CountAsync());

        // Complete Steps 2 and 3, then retry routing on the same completed version.
        var step3Id = Assert.IsType<ApproveStepResponseDto>(
            Assert.IsType<OkObjectResult>((await CreateApprovalStepsController(appDb, reviewer2, clock).ApproveStep(step2Id)).Result).Value).NextStep!.ApprovalStepId;
        await CreateApprovalStepsController(appDb, reviewer3, clock).ApproveStep(step3Id);

        var retryAfterComplete = await routingService.RouteDocumentToReviewerAsync(
            new RouteDocumentCommand(
                CaseId: caseEntity.Id,
                ChecklistItemId: primaryItem.Id,
                DocumentId: upload.DocumentId,
                DocumentVersionId: version.Id,
                DocumentVersionNumber: 1,
                ActorId: clientUser.Id,
                ActorName: clientUser.FullName,
                ActorRole: AppRoles.Client));

        Assert.True(retryAfterComplete.Routed);
        Assert.True(retryAfterComplete.AlreadyRouted);
        Assert.NotNull(retryAfterComplete.ApprovalStep);
        Assert.Equal(step3Id, retryAfterComplete.ApprovalStep!.Id);
        Assert.Equal(3, await appDb.ApprovalSteps.CountAsync()); // No reopened Step 1!
        Assert.Equal(OnboardingItemStatuses.Approved, (await appDb.OnboardingCaseItems.SingleAsync(i => i.Id == primaryItem.Id)).Status);
    }

    [Fact]
    public async Task Scenario10_ConcurrentFirstRouting_CreatesSingleRunAndSingleStep1()
    {
        var dbName = $"concurrent-route-{Guid.NewGuid()}";
        Guid caseId;
        Guid caseChecklistItemId;
        Guid clientUserId;
        string clientName;
        var docId = Guid.NewGuid();
        var docVersionId = Guid.NewGuid();

        await using (var seedDb = CreateAppDb(dbName))
        {
            var (clientUser, _, _, _, caseEntity, primaryItem, _) = await SeedThreeStepScenarioAsync(seedDb);
            caseId = caseEntity.Id;
            caseChecklistItemId = primaryItem.Id;
            clientUserId = clientUser.Id;
            clientName = clientUser.FullName;
        }

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<RouteDocumentResult> AttemptRouteAsync()
        {
            await using var db = CreateAppDb(dbName);
            var service = new ApprovalRoutingService(db, timeProvider: new MutableTimeProvider(FixedNowUtc));
            await barrier.Task;
            return await service.RouteDocumentToReviewerAsync(new RouteDocumentCommand(
                CaseId: caseId,
                ChecklistItemId: caseChecklistItemId,
                DocumentId: docId,
                DocumentVersionId: docVersionId,
                DocumentVersionNumber: 1,
                ActorId: clientUserId,
                ActorName: clientName,
                ActorRole: AppRoles.Client));
        }

        var t1 = AttemptRouteAsync();
        var t2 = AttemptRouteAsync();
        barrier.SetResult();

        var results = await Task.WhenAll(t1, t2);
        Assert.All(results, r => Assert.True(r.Routed));
        Assert.Equal(1, results.Count(r => !r.AlreadyRouted));
        Assert.Equal(1, results.Count(r => r.AlreadyRouted));
        Assert.Equal(results[0].ApprovalStep!.Id, results[1].ApprovalStep!.Id);

        await using var verifyDb = CreateAppDb(dbName);
        Assert.Equal(1, await verifyDb.ApprovalWorkflowRuns.CountAsync());
        Assert.Equal(1, await verifyDb.ApprovalSteps.CountAsync());
    }
}
