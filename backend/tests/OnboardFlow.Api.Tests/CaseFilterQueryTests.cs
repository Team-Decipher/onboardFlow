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
using OnboardFlow.Api.Modules.Cases.DTOs;
using OnboardFlow.Api.Modules.Cases.Repositories;
using OnboardFlow.Api.Modules.Cases.Services;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests;

public class CaseFilterQueryTests
{
    private static (AppDbContext db, CasesController controller) CreateControllerWithDb(
        string userRole = AppRoles.OnboardingManager)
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
            new(ClaimTypes.Role, userRole),
            new("role", userRole)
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

    [Fact]
    public void GetCasesAndGetFilters_RequireAdministratorOrOnboardingManager()
    {
        var controllerAuth = typeof(CasesController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(controllerAuth);

        foreach (var methodName in new[] { nameof(CasesController.GetCases), nameof(CasesController.GetFilters) })
        {
            var method = typeof(CasesController).GetMethod(methodName);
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

    [Fact]
    public async Task GetCases_CombinesSearchStatusClientTypeAndOwnerWithAndLogic()
    {
        var (db, controller) = CreateControllerWithDb(AppRoles.Administrator);

        var enterpriseType = new ClientType { Id = Guid.NewGuid(), Name = "Enterprise" };
        var smeType = new ClientType { Id = Guid.NewGuid(), Name = "SME" };
        db.ClientTypes.AddRange(enterpriseType, smeType);

        var maya = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Maya Chen",
            Email = "maya@onboardflow.com",
            Role = AppRoles.OnboardingManager
        };
        var kasun = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Kasun Jayawardena",
            Email = "kasun@onboardflow.com",
            Role = AppRoles.OnboardingManager
        };
        db.Users.AddRange(maya, kasun);

        var aureliaOrg = new ClientOrganisation { Id = Guid.NewGuid(), Name = "Aurelia Manufacturing Ltd" };
        var northstarOrg = new ClientOrganisation { Id = Guid.NewGuid(), Name = "Northstar Studio Ltd" };
        var meridianOrg = new ClientOrganisation { Id = Guid.NewGuid(), Name = "Meridian Foods Ltd" };
        db.ClientOrganisations.AddRange(aureliaOrg, northstarOrg, meridianOrg);

        db.OnboardingCases.AddRange(
            new OnboardingCase
            {
                Id = Guid.NewGuid(),
                ReferenceCode = "CASE-2026-0142",
                ClientOrganisationId = aureliaOrg.Id,
                ClientTypeId = enterpriseType.Id,
                OwnerUserId = maya.Id,
                Status = "In review"
            },
            new OnboardingCase
            {
                Id = Guid.NewGuid(),
                ReferenceCode = "CASE-2026-0143",
                ClientOrganisationId = northstarOrg.Id,
                ClientTypeId = smeType.Id,
                OwnerUserId = maya.Id,
                Status = "In review"
            },
            new OnboardingCase
            {
                Id = Guid.NewGuid(),
                ReferenceCode = "CASE-2026-0145",
                ClientOrganisationId = meridianOrg.Id,
                ClientTypeId = enterpriseType.Id,
                OwnerUserId = kasun.Id,
                Status = "Completed"
            }
        );
        await db.SaveChangesAsync();

        // Filter by clientType (Enterprise) + status (In progress) + owner (Maya) + search (Aurelia)
        var result = await controller.GetCases(
            search: "aurelia",
            stage: null,
            ownerId: maya.Id.ToString(),
            status: "In progress",
            clientType: enterpriseType.Id.ToString());

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<CaseSummaryDto>>(ok.Value).ToList();
        Assert.Single(items);
        Assert.Equal("CASE-2026-0142", items[0].CaseReference);
        Assert.Equal("Enterprise", items[0].ClientTypeName);

        // Filter by clientType name ("Enterprise") + status ("Complete")
        var completedEnterpriseResult = await controller.GetCases(
            search: null,
            stage: null,
            ownerId: null,
            status: "Complete",
            clientType: "Enterprise");

        var completedOk = Assert.IsType<OkObjectResult>(completedEnterpriseResult.Result);
        var completedItems = Assert.IsAssignableFrom<IEnumerable<CaseSummaryDto>>(completedOk.Value).ToList();
        Assert.Single(completedItems);
        Assert.Equal("CASE-2026-0145", completedItems[0].CaseReference);
    }

    [Fact]
    public async Task GetFilters_ReturnsClientTypesAndOwnersFromDatabase()
    {
        var (db, controller) = CreateControllerWithDb(AppRoles.OnboardingManager);

        var type = new ClientType { Id = Guid.NewGuid(), Name = "Partner" };
        var owner = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Maya Chen",
            Email = "maya@onboardflow.com",
            Role = AppRoles.OnboardingManager
        };
        var org = new ClientOrganisation { Id = Guid.NewGuid(), Name = "Cedar Advisory Ltd" };

        db.ClientTypes.Add(type);
        db.Users.Add(owner);
        db.ClientOrganisations.Add(org);
        db.OnboardingCases.Add(new OnboardingCase
        {
            Id = Guid.NewGuid(),
            ReferenceCode = "CASE-2026-0144",
            ClientOrganisationId = org.Id,
            ClientTypeId = type.Id,
            OwnerUserId = owner.Id,
            Status = "In review"
        });
        await db.SaveChangesAsync();

        var result = await controller.GetFilters();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var filters = Assert.IsType<CaseFilterOptionsDto>(ok.Value);
        Assert.Single(filters.ClientTypes);
        Assert.Equal("Partner", filters.ClientTypes[0].Name);
        Assert.Single(filters.Owners);
        Assert.Equal("Maya Chen", filters.Owners[0].FullName);
    }
}
