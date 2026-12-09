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
using Microsoft.Extensions.DependencyInjection;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Controllers;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Checklists.DTOs;
using OnboardFlow.Api.Modules.Checklists.Repositories;
using OnboardFlow.Api.Modules.Checklists.Services;
using OnboardFlow.Api.Modules.Checklists.Validators;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests.Approvals;

public class ChecklistApprovalWorkflowTests
{
    private static (
        AppDbContext db,
        ChecklistApprovalWorkflowController workflowController,
        ChecklistItemsController itemsController,
        ChecklistTemplatesController templatesController) CreateControllers(
        string actorRole = AppRoles.Administrator,
        string actorName = "Admin User",
        string actorEmail = "admin@onboardflow.com")
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);

        var validator = new UpdateChecklistItemApprovalStepsRequestValidator(db);
        var workflowService = new ChecklistApprovalWorkflowService(db, validator);
        var workflowController = new ChecklistApprovalWorkflowController(workflowService);

        var itemRepo = new ChecklistItemRepository(db);
        var itemService = new ChecklistItemService(itemRepo, db);
        var itemsController = new ChecklistItemsController(itemService);
        var templateService = new ChecklistTemplateService(db);
        var templatesController = new ChecklistTemplatesController(templateService);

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
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var httpContext = new DefaultHttpContext { User = principal };

        workflowController.ControllerContext = new ControllerContext { HttpContext = httpContext };
        itemsController.ControllerContext = new ControllerContext { HttpContext = httpContext };
        templatesController.ControllerContext = new ControllerContext { HttpContext = httpContext };

        return (db, workflowController, itemsController, templatesController);
    }

    private static async Task<(
        ChecklistTemplate template,
        ChecklistItem item,
        User legalReviewer,
        User financeReviewer,
        User finalReviewer,
        User inactiveReviewer,
        User managerUser)> SeedBaseScenarioAsync(AppDbContext db)
    {
        var template = new ChecklistTemplate
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise onboarding",
            Version = "v3"
        };
        var item = new ChecklistItem
        {
            Id = Guid.NewGuid(),
            ChecklistTemplateId = template.Id,
            DocumentName = "Signed Enterprise Agreement",
            IsRequired = true,
            OrderIndex = 1
        };

        var legalReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Amara Silva",
            Email = "amara.legal@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };
        var financeReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Kasun Perera",
            Email = "kasun.finance@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };
        var finalReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Rowan Ellis",
            Email = "rowan.final@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = true
        };
        var inactiveReviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Former Reviewer",
            Email = "former.reviewer@onboardflow.com",
            Role = AppRoles.Reviewer,
            IsActive = false
        };
        var managerUser = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Maya Chen",
            Email = "maya.manager@onboardflow.com",
            Role = AppRoles.OnboardingManager,
            IsActive = true
        };

        db.ChecklistTemplates.Add(template);
        db.ChecklistItems.Add(item);
        db.Users.AddRange(legalReviewer, financeReviewer, finalReviewer, inactiveReviewer, managerUser);
        await db.SaveChangesAsync();

        return (template, item, legalReviewer, financeReviewer, finalReviewer, inactiveReviewer, managerUser);
    }

    [Fact]
    public async Task SaveReorderAndRetrieve_ThreeStepSequence_PersistsAndReturnsOrderedStepsAndEligibleReviewers()
    {
        var (db, workflowController, _, _) = CreateControllers();
        var (template, item, legalReviewer, financeReviewer, finalReviewer, inactiveReviewer, managerUser) =
            await SeedBaseScenarioAsync(db);

        var initialRequest = new UpdateChecklistItemApprovalStepsRequestDto
        {
            Steps =
            [
                new() { SequenceOrder = 1, StepName = "Legal review", ReviewerId = legalReviewer.Id, DueInDays = 2 },
                new() { SequenceOrder = 2, StepName = "Finance review", ReviewerId = financeReviewer.Id, DueInDays = 3 },
                new() { SequenceOrder = 3, StepName = "Final approval", ReviewerId = finalReviewer.Id, DueInDays = 1 }
            ]
        };

        var putResult = await workflowController.UpdateApprovalSteps(template.Id, item.Id, initialRequest);
        var okPut = Assert.IsType<OkObjectResult>(putResult.Result);
        var workflowAfterPut = Assert.IsType<ChecklistItemApprovalWorkflowDto>(okPut.Value);

        Assert.Equal(item.Id, workflowAfterPut.ItemId);
        Assert.Equal("Signed Enterprise Agreement", workflowAfterPut.DocumentName);
        Assert.Equal(template.Id, workflowAfterPut.ChecklistId);
        Assert.Equal("Enterprise onboarding", workflowAfterPut.ChecklistName);
        Assert.Equal(
            new[] { "Legal review", "Finance review", "Final approval" },
            workflowAfterPut.Steps.Select(s => s.StepName).ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, workflowAfterPut.Steps.Select(s => s.SequenceOrder).ToArray());
        Assert.Equal(new[] { 2, 3, 1 }, workflowAfterPut.Steps.Select(s => s.DueInDays).ToArray());
        Assert.Equal(3, workflowAfterPut.EligibleReviewers.Count);
        Assert.DoesNotContain(workflowAfterPut.EligibleReviewers, r => r.Id == inactiveReviewer.Id || r.Id == managerUser.Id);

        // Reorder steps and verify replacement is atomic and reflected on GET
        var reorderRequest = new UpdateChecklistItemApprovalStepsRequestDto
        {
            Steps =
            [
                new() { SequenceOrder = 1, StepName = "Finance review", ReviewerId = financeReviewer.Id, DueInDays = 4 },
                new() { SequenceOrder = 2, StepName = "Legal review", ReviewerId = legalReviewer.Id, DueInDays = 2 },
                new() { SequenceOrder = 3, StepName = "Final approval", ReviewerId = finalReviewer.Id, DueInDays = 1 }
            ]
        };

        var reorderResult = await workflowController.UpdateApprovalSteps(template.Id, item.Id, reorderRequest);
        Assert.IsType<OkObjectResult>(reorderResult.Result);

        var getResult = await workflowController.GetApprovalSteps(template.Id, item.Id);
        var okGet = Assert.IsType<OkObjectResult>(getResult.Result);
        var workflowAfterGet = Assert.IsType<ChecklistItemApprovalWorkflowDto>(okGet.Value);

        Assert.Equal(
            new[] { "Finance review", "Legal review", "Final approval" },
            workflowAfterGet.Steps.Select(s => s.StepName).ToArray());
        Assert.Equal(
            new[] { financeReviewer.Id, legalReviewer.Id, finalReviewer.Id },
            workflowAfterGet.Steps.Select(s => s.ReviewerId).ToArray());

        var persistedSteps = await db.ChecklistItemApprovalSteps
            .Where(s => s.ChecklistItemId == item.Id)
            .OrderBy(s => s.SequenceOrder)
            .ToListAsync();
        Assert.Equal(3, persistedSteps.Count);
        Assert.Equal("Finance review", persistedSteps[0].StepName);
    }

    [Fact]
    public async Task ChecklistBuilderReadEndpoints_ReturnApprovalStepsAndSummary()
    {
        var (db, workflowController, itemsController, _) = CreateControllers();
        var (template, item, legalReviewer, financeReviewer, finalReviewer, _, _) =
            await SeedBaseScenarioAsync(db);

        await workflowController.UpdateApprovalSteps(
            template.Id,
            item.Id,
            new UpdateChecklistItemApprovalStepsRequestDto
            {
                Steps =
                [
                    new() { SequenceOrder = 1, StepName = "Legal review", ReviewerId = legalReviewer.Id, DueInDays = 2 },
                    new() { SequenceOrder = 2, StepName = "Finance review", ReviewerId = financeReviewer.Id, DueInDays = 2 },
                    new() { SequenceOrder = 3, StepName = "Final approval", ReviewerId = finalReviewer.Id, DueInDays = 1 }
                ]
            });

        var detailResult = await itemsController.GetTemplateDetail(template.Id);
        var detailOk = Assert.IsType<OkObjectResult>(detailResult.Result);
        var detail = Assert.IsType<ChecklistTemplateDetailDto>(detailOk.Value);
        var detailItem = Assert.Single(detail.Items);

        Assert.Equal(
            new[] { "Legal review", "Finance review", "Final approval" },
            detailItem.ApprovalStepSummary.ToArray());
        Assert.Equal(3, detailItem.ApprovalSteps.Count);

        var itemsResult = await itemsController.GetItems(template.Id);
        var itemsOk = Assert.IsType<OkObjectResult>(itemsResult.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<ChecklistItemDto>>(itemsOk.Value).ToList();
        var listItem = Assert.Single(items);

        Assert.Equal(
            new[] { "Legal review", "Finance review", "Final approval" },
            listItem.ApprovalStepSummary.ToArray());
    }

    [Fact]
    public async Task GetWorkflow_LegacySingleReviewerItem_ReturnsSingleStepFallback()
    {
        var (db, workflowController, itemsController, _) = CreateControllers();
        var (template, item, legalReviewer, _, _, _, _) = await SeedBaseScenarioAsync(db);
        item.AssignedReviewerId = legalReviewer.Id;
        item.DueDays = 5;
        await db.SaveChangesAsync();

        var getResult = await workflowController.GetApprovalSteps(template.Id, item.Id);
        var okGet = Assert.IsType<OkObjectResult>(getResult.Result);
        var workflow = Assert.IsType<ChecklistItemApprovalWorkflowDto>(okGet.Value);

        var singleStep = Assert.Single(workflow.Steps);
        Assert.Equal(1, singleStep.SequenceOrder);
        Assert.Equal(legalReviewer.Id, singleStep.ReviewerId);
        Assert.Equal("Amara Silva", singleStep.ReviewerName);
        Assert.Equal(5, singleStep.DueInDays);

        var itemsResult = await itemsController.GetItems(template.Id);
        var itemsOk = Assert.IsType<OkObjectResult>(itemsResult.Result);
        var itemDto = Assert.Single(Assert.IsAssignableFrom<IEnumerable<ChecklistItemDto>>(itemsOk.Value));
        Assert.Single(itemDto.ApprovalSteps);
        Assert.Single(itemDto.ApprovalStepSummary);
    }

    [Fact]
    public async Task UpdateWorkflow_DoesNotMutateExistingCaseApprovalSteps()
    {
        var (db, workflowController, _, _) = CreateControllers();
        var (template, item, legalReviewer, financeReviewer, finalReviewer, _, managerUser) =
            await SeedBaseScenarioAsync(db);

        var org = new ClientOrganisation
        {
            Id = Guid.NewGuid(),
            Name = "Northwind Holdings",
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
            ReferenceCode = "ONB-9001",
            ClientOrganisationId = org.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = managerUser.Id,
            TargetCompletionDate = DateTime.UtcNow.AddDays(14),
            Status = "In review"
        };
        var caseItem = new OnboardingCaseItem
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            ChecklistItemId = item.Id,
            DocumentName = item.DocumentName,
            Status = OnboardingItemStatuses.Approved
        };
        var decidedAt = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var decidedStep = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            CaseChecklistItemId = caseItem.Id,
            OnboardingCaseId = onboardingCase.Id,
            ReviewerId = legalReviewer.Id,
            ApprovedByUserId = legalReviewer.Id,
            SequenceOrder = 1,
            TotalSteps = 1,
            StepName = "Initial review",
            Status = ApprovalStepStatus.Approved,
            DecisionComment = "Looks good",
            ReviewedAtUtc = decidedAt,
            CreatedAtUtc = decidedAt.AddHours(-2)
        };

        db.ClientOrganisations.Add(org);
        db.ClientTypes.Add(clientType);
        db.OnboardingCases.Add(onboardingCase);
        db.OnboardingCaseItems.Add(caseItem);
        db.ApprovalSteps.Add(decidedStep);
        await db.SaveChangesAsync();

        var updateResult = await workflowController.UpdateApprovalSteps(
            template.Id,
            item.Id,
            new UpdateChecklistItemApprovalStepsRequestDto
            {
                Steps =
                [
                    new() { SequenceOrder = 1, StepName = "Finance review", ReviewerId = financeReviewer.Id, DueInDays = 2 },
                    new() { SequenceOrder = 2, StepName = "Final approval", ReviewerId = finalReviewer.Id, DueInDays = 3 }
                ]
            });

        Assert.IsType<OkObjectResult>(updateResult.Result);

        var untouchedStep = await db.ApprovalSteps.SingleAsync(s => s.Id == decidedStep.Id);
        Assert.Equal(ApprovalStepStatus.Approved, untouchedStep.Status);
        Assert.Equal(legalReviewer.Id, untouchedStep.ReviewerId);
        Assert.Equal("Initial review", untouchedStep.StepName);
        Assert.Equal("Looks good", untouchedStep.DecisionComment);
        Assert.Equal(decidedAt, untouchedStep.ReviewedAtUtc);
    }

    [Fact]
    public async Task GetAndPutWorkflow_WhenChecklistOrItemMissing_Returns404()
    {
        var (db, workflowController, _, _) = CreateControllers();
        var (template, item, legalReviewer, _, _, _, _) = await SeedBaseScenarioAsync(db);

        var missingItemGet = await workflowController.GetApprovalSteps(template.Id, Guid.NewGuid());
        Assert.IsType<NotFoundObjectResult>(missingItemGet.Result);

        var missingTemplateGet = await workflowController.GetApprovalSteps(Guid.NewGuid(), item.Id);
        Assert.IsType<NotFoundObjectResult>(missingTemplateGet.Result);

        var missingItemPut = await workflowController.UpdateApprovalSteps(
            template.Id,
            Guid.NewGuid(),
            new UpdateChecklistItemApprovalStepsRequestDto
            {
                Steps = [new() { SequenceOrder = 1, StepName = "Legal review", ReviewerId = legalReviewer.Id, DueInDays = 2 }]
            });
        Assert.IsType<NotFoundObjectResult>(missingItemPut.Result);
    }

    [Fact]
    public async Task UpdateWorkflow_EmptyStepsList_Returns400BadRequest()
    {
        var (db, workflowController, _, _) = CreateControllers();
        var (template, item, _, _, _, _, _) = await SeedBaseScenarioAsync(db);

        var result = await workflowController.UpdateApprovalSteps(
            template.Id,
            item.Id,
            new UpdateChecklistItemApprovalStepsRequestDto { Steps = [] });

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(db.ChecklistItemApprovalSteps);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 3)]
    [InlineData(2, 3)]
    public async Task UpdateWorkflow_DuplicateOrGappedSequenceOrders_Returns400BadRequest(int firstOrder, int secondOrder)
    {
        var (db, workflowController, _, _) = CreateControllers();
        var (template, item, legalReviewer, financeReviewer, _, _, _) = await SeedBaseScenarioAsync(db);

        var request = new UpdateChecklistItemApprovalStepsRequestDto
        {
            Steps =
            [
                new() { SequenceOrder = firstOrder, StepName = "Legal review", ReviewerId = legalReviewer.Id, DueInDays = 2 },
                new() { SequenceOrder = secondOrder, StepName = "Finance review", ReviewerId = financeReviewer.Id, DueInDays = 2 }
            ]
        };

        var result = await workflowController.UpdateApprovalSteps(template.Id, item.Id, request);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(db.ChecklistItemApprovalSteps);
    }

    [Theory]
    [InlineData("", 2)]
    [InlineData("   ", 2)]
    [InlineData("Legal review", 0)]
    [InlineData("Legal review", -3)]
    public async Task UpdateWorkflow_InvalidStepNameOrDueInDays_Returns400BadRequest(string stepName, int dueInDays)
    {
        var (db, workflowController, _, _) = CreateControllers();
        var (template, item, legalReviewer, _, _, _, _) = await SeedBaseScenarioAsync(db);

        var request = new UpdateChecklistItemApprovalStepsRequestDto
        {
            Steps =
            [
                new() { SequenceOrder = 1, StepName = stepName, ReviewerId = legalReviewer.Id, DueInDays = dueInDays }
            ]
        };

        var result = await workflowController.UpdateApprovalSteps(template.Id, item.Id, request);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(db.ChecklistItemApprovalSteps);
    }

    [Fact]
    public async Task UpdateWorkflow_InactiveNonExistentOrNonReviewerUser_Returns400BadRequest()
    {
        var (db, workflowController, _, _) = CreateControllers();
        var (template, item, _, _, _, inactiveReviewer, managerUser) = await SeedBaseScenarioAsync(db);

        var nonExistentResult = await workflowController.UpdateApprovalSteps(
            template.Id,
            item.Id,
            new UpdateChecklistItemApprovalStepsRequestDto
            {
                Steps = [new() { SequenceOrder = 1, StepName = "Legal review", ReviewerId = Guid.NewGuid(), DueInDays = 2 }]
            });
        Assert.IsType<BadRequestObjectResult>(nonExistentResult.Result);

        var inactiveResult = await workflowController.UpdateApprovalSteps(
            template.Id,
            item.Id,
            new UpdateChecklistItemApprovalStepsRequestDto
            {
                Steps = [new() { SequenceOrder = 1, StepName = "Legal review", ReviewerId = inactiveReviewer.Id, DueInDays = 2 }]
            });
        Assert.IsType<BadRequestObjectResult>(inactiveResult.Result);

        var nonReviewerResult = await workflowController.UpdateApprovalSteps(
            template.Id,
            item.Id,
            new UpdateChecklistItemApprovalStepsRequestDto
            {
                Steps = [new() { SequenceOrder = 1, StepName = "Legal review", ReviewerId = managerUser.Id, DueInDays = 2 }]
            });
        Assert.IsType<BadRequestObjectResult>(nonReviewerResult.Result);

        Assert.Empty(db.ChecklistItemApprovalSteps);
    }

    [Theory]
    [InlineData(AppRoles.Administrator, true)]
    [InlineData(AppRoles.OnboardingManager, false)]
    [InlineData(AppRoles.Reviewer, false)]
    [InlineData(AppRoles.Client, false)]
    public async Task RequireAdminPolicy_OnlyAllowsAdministratorRole(string role, bool expectedAuthorized)
    {
        var authAttribute = typeof(ChecklistApprovalWorkflowController)
            .GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttribute);
        Assert.Equal(AuthorizationPolicies.RequireAdmin, authAttribute.Policy);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(AuthorizationPolicies.Configure);

        using var provider = services.BuildServiceProvider();
        var authorizationService = provider.GetRequiredService<IAuthorizationService>();

        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Role, role)
            ],
            "TestAuth"));

        var result = await authorizationService.AuthorizeAsync(user, resource: null, AuthorizationPolicies.RequireAdmin);
        Assert.Equal(expectedAuthorized, result.Succeeded);
    }

    [Fact]
    public async Task UpdateWorkflow_WritesAuditEntry()
    {
        var (db, workflowController, _, _) = CreateControllers(
            actorRole: AppRoles.Administrator,
            actorName: "System Lead",
            actorEmail: "system.lead@onboardflow.com");
        var (template, item, legalReviewer, financeReviewer, _, _, _) = await SeedBaseScenarioAsync(db);

        var response = await workflowController.UpdateApprovalSteps(
            template.Id,
            item.Id,
            new UpdateChecklistItemApprovalStepsRequestDto
            {
                Steps =
                [
                    new() { SequenceOrder = 1, StepName = "Legal review", ReviewerId = legalReviewer.Id, DueInDays = 2 },
                    new() { SequenceOrder = 2, StepName = "Finance review", ReviewerId = financeReviewer.Id, DueInDays = 3 }
                ]
            });

        Assert.IsType<OkObjectResult>(response.Result);

        var audit = await db.AuditLogs.FirstOrDefaultAsync(a => a.Action == "Approval workflow updated");
        Assert.NotNull(audit);
        Assert.Equal("System Lead", audit.ActorName);
        Assert.Equal("system.lead@onboardflow.com", audit.ActorEmail);
        Assert.Equal(AppRoles.Administrator, audit.ActorRole);
        Assert.Equal(nameof(ChecklistItem), audit.TargetEntity);
        Assert.Equal(item.Id.ToString(), audit.TargetId);
        Assert.Contains("Signed Enterprise Agreement", audit.Details);
        Assert.Contains("Enterprise onboarding", audit.Details);
        Assert.Contains("Legal review", audit.Details);
        Assert.Contains("Finance review", audit.Details);
    }
}
