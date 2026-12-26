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
using Xunit;

namespace OnboardFlow.Api.Tests;

public class ClientTypesControllerTests
{
    private (AppDbContext db, ClientTypesController controller) CreateControllerWithDb(
        string userRole = AppRoles.Administrator,
        string userEmail = "admin@onboardflow.com",
        bool includeClaims = true)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);
        var controller = new ClientTypesController(db);

        if (includeClaims)
        {
            var claims = new List<Claim>
            {
                new Claim("userId", Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Email, userEmail),
                new Claim(ClaimTypes.Name, userEmail),
                new Claim(ClaimTypes.Role, userRole)
            };
            var identity = new ClaimsIdentity(claims, "TestAuth");
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(identity)
                }
            };
        }
        else
        {
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity("TestAuth"))
                }
            };
        }

        return (db, controller);
    }

    private async Task<(Guid id, string name)> SeedClientTypeAsync(AppDbContext db, string name)
    {
        var ct = new ClientType
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = $"Description for {name}"
        };
        db.ClientTypes.Add(ct);
        await db.SaveChangesAsync();
        return (ct.Id, ct.Name);
    }

    [Fact]
    public async Task GetAll_ReturnsAllClientTypesOrderedByCreatedAtUtc()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var older = new ClientType { Id = Guid.NewGuid(), Name = "Enterprise", CreatedAtUtc = DateTime.UtcNow.AddDays(-2) };
        var newer = new ClientType { Id = Guid.NewGuid(), Name = "SME", CreatedAtUtc = DateTime.UtcNow.AddDays(-1) };
        db.ClientTypes.AddRange(older, newer);
        await db.SaveChangesAsync();

        // Act
        var actionResult = await controller.GetAll();

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var dtos = Assert.IsAssignableFrom<IEnumerable<ClientTypeDto>>(okResult.Value).ToList();
        Assert.Equal(2, dtos.Count);
        Assert.Equal("Enterprise", dtos[0].Name);
        Assert.Equal("SME", dtos[1].Name);
    }

    [Fact]
    public async Task GetById_ExistingId_Returns200WithTemplateDetails()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (id, name) = await SeedClientTypeAsync(db, "Enterprise");
        var template = new ChecklistTemplate
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise Onboarding",
            Version = "v2",
            RequiredCount = 3,
            OptionalCount = 1
        };
        db.ChecklistTemplates.Add(template);
        db.ClientTypes.Single(c => c.Id == id).DefaultChecklistTemplateId = template.Id;
        await db.SaveChangesAsync();

        // Act
        var actionResult = await controller.GetById(id);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var dto = Assert.IsType<ClientTypeDto>(okResult.Value);
        Assert.Equal(id, dto.Id);
        Assert.Equal(name, dto.Name);
        Assert.Equal(template.Id, dto.DefaultChecklistTemplateId);
        Assert.Equal("Enterprise Onboarding", dto.DefaultChecklistTemplateName);
        Assert.Equal("v2", dto.DefaultChecklistTemplateVersion);
        Assert.Equal("Enterprise Onboarding · v2", dto.DefaultChecklistTemplateDisplayName);
        Assert.Equal(3, dto.RequiredCount);
        Assert.Equal(1, dto.OptionalCount);
    }

    [Fact]
    public async Task GetById_MissingId_Returns404NotFound()
    {
        // Arrange
        var (_, controller) = await Task.Run(() => CreateControllerWithDb());
        var missingId = Guid.NewGuid();

        // Act
        var actionResult = await controller.GetById(missingId);

        // Assert
        var notFound = Assert.IsType<NotFoundObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
    }

    [Fact]
    public async Task Create_ValidDto_Returns201AndPersistsClientType()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var dto = new CreateClientTypeDto
        {
            Name = "  Healthcare  ",
            Description = "Healthcare sector"
        };

        // Act
        var actionResult = await controller.Create(dto);

        // Assert
        var created = Assert.IsType<CreatedAtActionResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);

        var persisted = Assert.IsType<ClientTypeDto>(created.Value);
        Assert.Equal("Healthcare", persisted.Name);
        Assert.Equal("Healthcare sector", persisted.Description);
        Assert.Equal("System administrator", persisted.CreatedBy);

        var entity = await db.ClientTypes.SingleAsync(c => c.Id == persisted.Id);
        Assert.Equal("Healthcare", entity.Name);
        Assert.Equal("Healthcare sector", entity.Description);
    }

    [Fact]
    public async Task Create_WithValidTemplateId_Returns201AndAssignsDefaultTemplate()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var template = new ChecklistTemplate { Id = Guid.NewGuid(), Name = "Default Template", Version = "v1" };
        db.ChecklistTemplates.Add(template);
        await db.SaveChangesAsync();

        var dto = new CreateClientTypeDto
        {
            Name = "Finance",
            Description = "Finance sector",
            DefaultChecklistTemplateId = template.Id
        };

        // Act
        var actionResult = await controller.Create(dto);

        // Assert
        var created = Assert.IsType<CreatedAtActionResult>(actionResult.Result);
        var persisted = Assert.IsType<ClientTypeDto>(created.Value);
        Assert.Equal(template.Id, persisted.DefaultChecklistTemplateId);

        var entity = await db.ClientTypes.SingleAsync(c => c.Id == persisted.Id);
        Assert.Equal(template.Id, entity.DefaultChecklistTemplateId);
    }

    [Fact]
    public async Task Create_DuplicateName_Returns400BadRequest()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        await SeedClientTypeAsync(db, "Enterprise");

        var dto = new CreateClientTypeDto { Name = "  ENTERPRISE " };

        // Act
        var actionResult = await controller.Create(dto);

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task Create_NonExistentTemplateId_Returns400BadRequest()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var dto = new CreateClientTypeDto
        {
            Name = "Logistics",
            DefaultChecklistTemplateId = Guid.NewGuid()
        };

        // Act
        var actionResult = await controller.Create(dto);

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task Create_InvalidModelState_Returns400BadRequest()
    {
        // Arrange
        var (_, controller) = await Task.Run(() => CreateControllerWithDb());
        controller.ModelState.AddModelError("Name", "The Name field is required.");

        var dto = new CreateClientTypeDto { Name = "" };

        // Act
        var actionResult = await controller.Create(dto);

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task Update_ValidDto_Returns200AndUpdatesClientType()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (id, _) = await SeedClientTypeAsync(db, "Enterprise");
        var dto = new UpdateClientTypeDto
        {
            Name = "Enterprise Plus",
            Description = "Updated description"
        };

        // Act
        var actionResult = await controller.Update(id, dto);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var dto2 = Assert.IsType<ClientTypeDto>(okResult.Value);
        Assert.Equal("Enterprise Plus", dto2.Name);
        Assert.Equal("Updated description", dto2.Description);

        var entity = await db.ClientTypes.SingleAsync(c => c.Id == id);
        Assert.Equal("Enterprise Plus", entity.Name);
        Assert.Equal("Updated description", entity.Description);
    }

    [Fact]
    public async Task Update_MissingId_Returns404NotFound()
    {
        // Arrange
        var (_, controller) = await Task.Run(() => CreateControllerWithDb());
        var dto = new UpdateClientTypeDto { Name = "New" };

        // Act
        var actionResult = await controller.Update(Guid.NewGuid(), dto);

        // Assert
        var notFound = Assert.IsType<NotFoundObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
    }

    [Fact]
    public async Task Update_DuplicateNameForDifferentId_Returns400BadRequest()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (id1, _) = await SeedClientTypeAsync(db, "Enterprise");
        var (id2, _) = await SeedClientTypeAsync(db, "SME");

        var dto = new UpdateClientTypeDto { Name = "enterprise" }; // case-insensitive duplicate of id1

        // Act
        var actionResult = await controller.Update(id2, dto);

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        Assert.NotEqual(id1, id2);
    }

    [Fact]
    public async Task Update_NonExistentTemplateId_Returns400BadRequest()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (id, _) = await SeedClientTypeAsync(db, "Enterprise");

        var dto = new UpdateClientTypeDto
        {
            Name = "Enterprise",
            DefaultChecklistTemplateId = Guid.NewGuid()
        };

        // Act
        var actionResult = await controller.Update(id, dto);

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task Delete_ExistingId_Returns204NoContent()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (id, _) = await SeedClientTypeAsync(db, "Legacy");

        // Act
        var actionResult = await controller.Delete(id);

        // Assert
        Assert.IsType<NoContentResult>(actionResult);
        Assert.Null(await db.ClientTypes.FindAsync(id));
    }

    [Fact]
    public async Task Delete_MissingId_Returns404NotFound()
    {
        // Arrange
        var (_, controller) = await Task.Run(() => CreateControllerWithDb());

        // Act
        var actionResult = await controller.Delete(Guid.NewGuid());

        // Assert
        var notFound = Assert.IsType<NotFoundObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
    }

    [Fact]
    public void Endpoints_DoNotRequireAuthorization_DocumentsMissingAuthorizeAttribute()
    {
        // Pre-existing RBAC gap: ClientTypesController exposes no [Authorize] attributes,
        // so 401/403 are not enforced by the controller. These assertions document that
        // all endpoints are reachable without authorization and regardless of role.
        var type = typeof(ClientTypesController);
        var methods = new[]
        {
            nameof(ClientTypesController.GetAll),
            nameof(ClientTypesController.GetById),
            nameof(ClientTypesController.GetTemplates),
            nameof(ClientTypesController.Create),
            nameof(ClientTypesController.Update),
            nameof(ClientTypesController.Delete)
        };

        foreach (var methodName in methods)
        {
            var method = type.GetMethod(methodName);
            Assert.NotNull(method);
            var authAttr = method.GetCustomAttribute<AuthorizeAttribute>();
            Assert.Null(authAttr); // no per-method authorize
        }

        var classAuth = type.GetCustomAttribute<AuthorizeAttribute>();
        Assert.Null(classAuth); // no class-level authorize
    }

    [Fact]
    public async Task Create_AsNonAdministrator_Returns201_DocumentsMissing403Enforcement()
    {
        // Arrange
        var (_, controller) = await Task.Run(() => CreateControllerWithDb(
            userRole: AppRoles.Reviewer, userEmail: "reviewer@onboardflow.com"));
        var dto = new CreateClientTypeDto { Name = "Reviewer Created Type" };

        // Act
        var actionResult = await controller.Create(dto);

        // Assert
        // A 403 would be expected if authorization were enforced; it is not.
        var created = Assert.IsType<CreatedAtActionResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
    }

    [Fact]
    public async Task Create_WithoutAuthenticationClaims_Returns201_DocumentsMissing401Enforcement()
    {
        // Arrange
        var (_, controller) = await Task.Run(() => CreateControllerWithDb(includeClaims: false));
        var dto = new CreateClientTypeDto { Name = "No Auth Type" };

        // Act
        var actionResult = await controller.Create(dto);

        // Assert
        // A 401 would be expected if authentication were enforced; it is not.
        var created = Assert.IsType<CreatedAtActionResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
    }
}