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
using OnboardFlow.Api.Modules.Cases.DTOs;
using OnboardFlow.Api.Modules.Cases.Repositories;
using OnboardFlow.Api.Modules.Cases.Services;
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests;

public class CaseDetailsQueryTests
{
    private (AppDbContext db, CasesController controller) CreateControllerWithDb(
        string userRole = AppRoles.OnboardingManager,
        string userEmail = "maya.chen@onboardflow.com")
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);

        var repo = new CaseRepository(db);
        var service = new CaseQueryService(repo);
        var controller = new CasesController(service);

        var claims = new List<Claim>
        {
            new("userId", Guid.NewGuid().ToString()),
            new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new(ClaimTypes.Email, userEmail),
            new("email", userEmail),
            new(ClaimTypes.Name, "Maya Chen"),
            new(ClaimTypes.Role, userRole),
            new("role", userRole)
        };

        var identity = new ClaimsIdentity(claims, "TestAuth");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(identity)
            }
        };

        return (db, controller);
    }

    [Fact]
    public void GetCaseById_HasAuthorizedRoles_ForAdministratorOnboardingManagerAndReviewer()
    {
        var method = typeof(CasesController).GetMethod(nameof(CasesController.GetCaseById));
        Assert.NotNull(method);

        var authAttr = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttr);
        Assert.NotNull(authAttr.Roles);

        var roles = authAttr.Roles.Split(',').Select(r => r.Trim()).ToList();
        Assert.Equal(4, roles.Count);
        Assert.Contains(AppRoles.Administrator, roles);
        Assert.Contains(AppRoles.OnboardingManager, roles);
        Assert.Contains(AppRoles.Reviewer, roles);
        Assert.Contains(AppRoles.Client, roles);
        Assert.DoesNotContain("Onboarding Manager", roles);
    }

    [Fact]
    public async Task GetCaseById_ReturnsNotFound_WhenCaseDoesNotExist()
    {
        var (_, controller) = CreateControllerWithDb();
        var nonExistentId = Guid.NewGuid().ToString();

        var result = await controller.GetCaseById(nonExistentId);

        var notFoundResult = Assert.IsType<NotFoundObjectResult>(result.Result);
        Assert.Equal(404, notFoundResult.StatusCode);
    }

    [Fact]
    public async Task GetCaseById_ReturnsOkWithCaseDetailDto_WhenCaseExists()
    {
        var (db, controller) = CreateControllerWithDb();

        var template = new ChecklistTemplate
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise onboarding",
            Version = "v3"
        };
        db.ChecklistTemplates.Add(template);

        var clientType = new ClientType
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise",
            DefaultChecklistTemplateId = template.Id,
            DefaultChecklistTemplate = template
        };
        db.ClientTypes.Add(clientType);

        var org = new ClientOrganisation
        {
            Id = Guid.NewGuid(),
            Name = "Aurelia Manufacturing Ltd",
            RegistrationNumber = "CL-1042"
        };
        db.ClientOrganisations.Add(org);

        var owner = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Maya Chen",
            Email = "maya.chen@onboardflow.com",
            Role = AppRoles.OnboardingManager
        };
        db.Users.Add(owner);

        var reviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Rowan Ellis",
            Email = "rowan.ellis@onboardflow.com",
            Role = AppRoles.Reviewer
        };
        db.Users.Add(reviewer);

        var onboardingCase = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2026-0142",
            ClientOrganisationId = org.Id,
            ClientOrganisation = org,
            ClientTypeId = clientType.Id,
            ClientType = clientType,
            OwnerUserId = owner.Id,
            OwnerUser = owner,
            TargetCompletionDate = DateTime.UtcNow.AddDays(14),
            Status = "In review",
            CreatedAtUtc = new DateTime(2026, 10, 12, 0, 0, 0, DateTimeKind.Utc),
            Items = new List<OnboardingCaseItem>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    DocumentName = "Company registration",
                    IsRequired = true,
                    OrderIndex = 1,
                    Status = "Approved",
                    AssignedReviewerId = reviewer.Id,
                    AssignedReviewer = reviewer
                },
                new()
                {
                    Id = Guid.NewGuid(),
                    DocumentName = "Ownership declaration",
                    IsRequired = true,
                    OrderIndex = 2,
                    Status = "In review",
                    AssignedReviewerId = reviewer.Id,
                    AssignedReviewer = reviewer
                },
                new()
                {
                    Id = Guid.NewGuid(),
                    DocumentName = "Tax certificate",
                    IsRequired = true,
                    OrderIndex = 3,
                    Status = "Needs correction",
                    AssignedReviewerId = reviewer.Id,
                    AssignedReviewer = reviewer
                },
                new()
                {
                    Id = Guid.NewGuid(),
                    DocumentName = "Company profile",
                    IsRequired = false,
                    OrderIndex = 4,
                    Status = "Missing",
                    AssignedReviewerId = reviewer.Id,
                    AssignedReviewer = reviewer
                }
            }
        };
        db.OnboardingCases.Add(onboardingCase);

        var approvalStep = new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = onboardingCase.Id,
            CaseChecklistItemId = onboardingCase.Items.ElementAt(1).Id,
            ReviewerId = reviewer.Id,
            Reviewer = reviewer,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Pending,
            DueDate = new DateTime(2026, 10, 16, 0, 0, 0, DateTimeKind.Utc)
        };
        db.ApprovalSteps.Add(approvalStep);

        var auditEntry = new AuditEntry
        {
            Id = Guid.NewGuid(),
            Action = "CASE_CREATED",
            ActorName = "Maya Chen",
            RelatedCaseId = onboardingCase.Id,
            TargetEntity = "OnboardingCase",
            TargetId = onboardingCase.Id.ToString(),
            Details = "Case CASE-2026-0142 initialized",
            TimestampUtc = new DateTime(2026, 10, 12, 9, 0, 0, DateTimeKind.Utc)
        };
        db.AuditLogs.Add(auditEntry);

        await db.SaveChangesAsync();

        var result = await controller.GetCaseById(onboardingCase.Id.ToString());

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<CaseDetailDto>(okResult.Value);

        Assert.Equal(onboardingCase.Id, detail.Id);
        Assert.Equal("CASE-2026-0142", detail.CaseReference);
        Assert.Equal("CL-1042", detail.ClientCode);
        Assert.Equal("Aurelia Manufacturing Ltd", detail.ClientOrganisationName);
        Assert.Equal("Enterprise", detail.ClientTypeName);
        Assert.Contains("Enterprise onboarding", detail.ChecklistTemplateName);
        Assert.Equal("Maya Chen", detail.CaseOwnerName);
        Assert.Equal("In progress", detail.Status);

        Assert.Equal(4, detail.ChecklistItems.Count);
        Assert.Equal(1, detail.RequiredApprovedCount);
        Assert.Equal(3, detail.RequiredTotalCount);
        Assert.Equal(33, detail.ProgressPercentage);
        Assert.Equal(
            "Needs correction",
            detail.ChecklistItems.Single(i => i.DocumentName == "Tax certificate").Status);

        Assert.Single(detail.ApprovalSteps);
        Assert.Equal("Legal Review", detail.ApprovalSteps[0].Step);
        Assert.Equal("Rowan Ellis", detail.ApprovalSteps[0].Reviewer);

        Assert.Single(detail.TimelineEvents);
        Assert.Equal("case created", detail.TimelineEvents[0].Title);
        Assert.NotNull(detail.AttentionBannerMessage);
    }

    [Fact]
    public async Task GetCaseById_WorksWithReferenceCode_AndReturnsEmptyListsWhenNoRelatedRecordsExist()
    {
        var (db, controller) = CreateControllerWithDb();

        var org = new ClientOrganisation
        {
            Id = Guid.NewGuid(),
            Name = "Northstar Studio Ltd"
        };
        db.ClientOrganisations.Add(org);

        var owner = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Maya Chen",
            Email = "maya.chen@onboardflow.com",
            Role = AppRoles.OnboardingManager
        };
        db.Users.Add(owner);

        var clientType = new ClientType
        {
            Id = Guid.NewGuid(),
            Name = "SME"
        };
        db.ClientTypes.Add(clientType);

        var onboardingCase = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2026-0143",
            ClientOrganisationId = org.Id,
            ClientOrganisation = org,
            ClientTypeId = clientType.Id,
            ClientType = clientType,
            OwnerUserId = owner.Id,
            OwnerUser = owner,
            Status = "In review"
        };
        db.OnboardingCases.Add(onboardingCase);
        await db.SaveChangesAsync();

        var result = await controller.GetCaseById("CASE-2026-0143");

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<CaseDetailDto>(okResult.Value);
        Assert.Equal("CASE-2026-0143", detail.CaseReference);
        Assert.Equal("Northstar Studio Ltd", detail.ClientOrganisationName);
        Assert.Empty(detail.ChecklistItems);
        Assert.Empty(detail.ApprovalSteps);
        Assert.Empty(detail.TimelineEvents);
        Assert.Null(detail.AttentionBannerMessage);
    }

    [Fact]
    public async Task GetCaseById_ReturnsMostRecentCaseDeterministically_WhenMultipleCasesMatchOrganisationName()
    {
        var (db, controller) = CreateControllerWithDb();

        var org = new ClientOrganisation
        {
            Id = Guid.NewGuid(),
            Name = "Cedar Advisory Ltd"
        };
        db.ClientOrganisations.Add(org);

        var owner = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Maya Chen",
            Email = "maya.chen@onboardflow.com",
            Role = AppRoles.OnboardingManager
        };
        db.Users.Add(owner);

        var clientType = new ClientType
        {
            Id = Guid.NewGuid(),
            Name = "Partner"
        };
        db.ClientTypes.Add(clientType);

        var olderCase = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2026-0100",
            ClientOrganisationId = org.Id,
            ClientOrganisation = org,
            ClientTypeId = clientType.Id,
            ClientType = clientType,
            OwnerUserId = owner.Id,
            OwnerUser = owner,
            CreatedAtUtc = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var newerCase = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2026-0200",
            ClientOrganisationId = org.Id,
            ClientOrganisation = org,
            ClientTypeId = clientType.Id,
            ClientType = clientType,
            OwnerUserId = owner.Id,
            OwnerUser = owner,
            CreatedAtUtc = new DateTime(2026, 10, 20, 0, 0, 0, DateTimeKind.Utc)
        };
        db.OnboardingCases.AddRange(olderCase, newerCase);
        await db.SaveChangesAsync();

        var result = await controller.GetCaseById("Cedar Advisory Ltd");

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<CaseDetailDto>(okResult.Value);
        Assert.Equal("CASE-2026-0200", detail.CaseReference);
    }
}
