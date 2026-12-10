using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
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

public class ClientOwnCaseQueryTests
{
    private static (AppDbContext db, CasesController controller) CreateClientController(
        Guid? clientIdClaim,
        string claimName = "clientId")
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
            new(ClaimTypes.Role, AppRoles.Client),
            new("role", AppRoles.Client)
        };

        if (clientIdClaim.HasValue)
        {
            claims.Add(new Claim(claimName, clientIdClaim.Value.ToString()));
        }

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"))
            }
        };

        return (db, controller);
    }

    private static async Task<(OnboardingCase clientACase, OnboardingCase clientBCase)> SeedTwoClientCasesAsync(AppDbContext db)
    {
        var template = new ChecklistTemplate { Id = Guid.NewGuid(), Name = "Enterprise onboarding", Version = "v3" };
        var clientType = new ClientType
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise",
            DefaultChecklistTemplateId = template.Id,
            DefaultChecklistTemplate = template
        };
        var owner = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Maya Chen",
            Email = "maya@onboardflow.com",
            Role = AppRoles.OnboardingManager
        };
        var reviewer = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Rowan Ellis",
            Email = "rowan@onboardflow.com",
            Role = AppRoles.Reviewer
        };

        var orgA = new ClientOrganisation { Id = Guid.NewGuid(), Name = "Aurelia Manufacturing Ltd" };
        var orgB = new ClientOrganisation { Id = Guid.NewGuid(), Name = "Other Client Corp" };

        db.ChecklistTemplates.Add(template);
        db.ClientTypes.Add(clientType);
        db.Users.AddRange(owner, reviewer);
        db.ClientOrganisations.AddRange(orgA, orgB);

        var rejectedItemId = Guid.NewGuid();
        var caseA = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2026-0142",
            ClientOrganisationId = orgA.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = owner.Id,
            Status = "In review",
            Items = new List<OnboardingCaseItem>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    DocumentName = "Company registration",
                    IsRequired = true,
                    OrderIndex = 1,
                    Status = OnboardingItemStatuses.Approved,
                    AssignedReviewerId = reviewer.Id
                },
                new()
                {
                    Id = rejectedItemId,
                    DocumentName = "Tax certificate",
                    IsRequired = true,
                    OrderIndex = 2,
                    Status = OnboardingItemStatuses.NeedsCorrection,
                    AssignedReviewerId = reviewer.Id
                }
            }
        };

        var caseB = new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2026-9999",
            ClientOrganisationId = orgB.Id,
            ClientTypeId = clientType.Id,
            OwnerUserId = owner.Id,
            Status = "In review",
            Items = new List<OnboardingCaseItem>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    DocumentName = "Secret Document",
                    IsRequired = true,
                    OrderIndex = 1,
                    Status = OnboardingItemStatuses.Missing,
                    AssignedReviewerId = reviewer.Id
                }
            }
        };

        db.OnboardingCases.AddRange(caseA, caseB);
        db.ApprovalSteps.Add(new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseA.Id,
            CaseChecklistItemId = rejectedItemId,
            ReviewerId = reviewer.Id,
            SequenceOrder = 1,
            Status = ApprovalStepStatus.Rejected,
            DecisionComment = "The tax reference is not legible."
        });

        await db.SaveChangesAsync();
        return (caseA, caseB);
    }

    [Fact]
    public async Task GetMyCase_ReturnsOnlyOwnClientCaseWithStatusAndChecklist_UsingClientIdClaim()
    {
        var (db, _) = CreateClientController(null);
        var (caseA, _) = await SeedTwoClientCasesAsync(db);

        // Bind controller to Client A's clientId claim
        var claims = new List<Claim>
        {
            new("userId", Guid.NewGuid().ToString()),
            new(ClaimTypes.Role, AppRoles.Client),
            new("clientId", caseA.ClientOrganisationId.ToString())
        };
        var controller = new CasesController(new CaseQueryService(new CaseRepository(db)))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth")) }
            }
        };

        var result = await controller.GetMyCase();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<CaseDetailDto>(ok.Value);
        Assert.Equal(caseA.Id, detail.Id);
        Assert.Equal("CASE-2026-0142", detail.CaseReference);
        Assert.Equal("Aurelia Manufacturing Ltd", detail.ClientOrganisationName);
        Assert.Equal("In progress", detail.Status);
        Assert.Equal(2, detail.ChecklistItems.Count);
        Assert.Equal("The tax reference is not legible.", detail.ChecklistItems[1].RejectionComment);
    }

    [Fact]
    public async Task GetMyCases_ReturnsOnlyOwnClientCases_ExcludingOtherClients()
    {
        var (db, _) = CreateClientController(null);
        var (caseA, _) = await SeedTwoClientCasesAsync(db);

        var claims = new List<Claim>
        {
            new("userId", Guid.NewGuid().ToString()),
            new(ClaimTypes.Role, AppRoles.Client),
            new("clientOrganisationId", caseA.ClientOrganisationId.ToString())
        };
        var controller = new CasesController(new CaseQueryService(new CaseRepository(db)))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth")) }
            }
        };

        var result = await controller.GetMyCases();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<CaseSummaryDto>>(ok.Value).ToList();
        Assert.Single(items);
        Assert.Equal(caseA.ClientOrganisationId, items[0].ClientOrganisationId);
        Assert.Equal("CASE-2026-0142", items[0].CaseReference);
    }

    [Fact]
    public async Task GetMyCase_ReturnsForbidden_WhenClientIdClaimIsMissing()
    {
        var (db, controller) = CreateClientController(null);
        await SeedTwoClientCasesAsync(db);

        var result = await controller.GetMyCase();

        var forbidden = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task GetCaseById_ReturnsForbidden_WhenClientRequestsAnotherClientsCase()
    {
        var (db, _) = CreateClientController(null);
        var (caseA, caseB) = await SeedTwoClientCasesAsync(db);

        var claims = new List<Claim>
        {
            new("userId", Guid.NewGuid().ToString()),
            new(ClaimTypes.Role, AppRoles.Client),
            new("clientId", caseA.ClientOrganisationId.ToString())
        };
        var controller = new CasesController(new CaseQueryService(new CaseRepository(db)))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth")) }
            }
        };

        var result = await controller.GetCaseById(caseB.Id.ToString());

        var forbidden = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task GetCaseById_ReturnsOk_WhenClientRequestsOwnCase()
    {
        var (db, _) = CreateClientController(null);
        var (caseA, _) = await SeedTwoClientCasesAsync(db);

        var claims = new List<Claim>
        {
            new("userId", Guid.NewGuid().ToString()),
            new(ClaimTypes.Role, AppRoles.Client),
            new("clientId", caseA.ClientOrganisationId.ToString())
        };
        var controller = new CasesController(new CaseQueryService(new CaseRepository(db)))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth")) }
            }
        };

        var result = await controller.GetCaseById(caseA.Id.ToString());

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<CaseDetailDto>(ok.Value);
        Assert.Equal(caseA.Id, detail.Id);
        Assert.Equal("CASE-2026-0142", detail.CaseReference);
    }
}
