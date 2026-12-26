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
using Microsoft.EntityFrameworkCore.Metadata;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Controllers;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Checklists.DTOs;
using OnboardFlow.Api.Modules.Checklists.Repositories;
using OnboardFlow.Api.Modules.Checklists.Services;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using Xunit;

namespace OnboardFlow.Api.Tests;

public class ChecklistItemAddRemoveTests
{
    private (AppDbContext db, ChecklistItemsController controller) CreateControllerWithDb(
        string userRole = AppRoles.Administrator,
        string userEmail = "admin@onboardflow.com",
        bool includeClaims = true)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);

        var repo = new ChecklistItemRepository(db);
        var service = new ChecklistItemService(repo, db);
        var controller = new ChecklistItemsController(service);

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

    private static async Task<(ChecklistTemplate template, List<ChecklistItem> items)> SeedTemplateWithItemsAsync(
        AppDbContext db,
        int requiredCount,
        int optionalCount,
        int startOrder = 1)
    {
        var template = new ChecklistTemplate
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise Onboarding",
            Version = "v1"
        };
        db.ChecklistTemplates.Add(template);

        var items = new List<ChecklistItem>();
        for (int i = 0; i < requiredCount; i++)
        {
            items.Add(new ChecklistItem
            {
                Id = Guid.NewGuid(),
                ChecklistTemplateId = template.Id,
                DocumentName = $"Required {i + 1}",
                IsRequired = true,
                OrderIndex = startOrder + i,
                CreatedAtUtc = DateTime.UtcNow.AddSeconds(i)
            });
        }
        for (int i = 0; i < optionalCount; i++)
        {
            items.Add(new ChecklistItem
            {
                Id = Guid.NewGuid(),
                ChecklistTemplateId = template.Id,
                DocumentName = $"Optional {i + 1}",
                IsRequired = false,
                OrderIndex = startOrder + requiredCount + i,
                CreatedAtUtc = DateTime.UtcNow.AddSeconds(requiredCount + i)
            });
        }
        await db.ChecklistItems.AddRangeAsync(items);
        await db.SaveChangesAsync();
        return (template, items);
    }

    // ---------------- US-14: Add Item ----------------

    [Fact]
    public async Task AddItem_AssignsNextSequentialOrderIndex_WhenNoIndexProvided()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (template, items) = await SeedTemplateWithItemsAsync(db, requiredCount: 2, optionalCount: 1);

        var dto = new CreateChecklistItemDto { DocumentName = "New Document" };

        // Act
        var actionResult = await controller.AddItem(template.Id, dto);

        // Assert
        var created = Assert.IsType<CreatedAtActionResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var itemDto = Assert.IsType<ChecklistItemDto>(created.Value);
        Assert.Equal(4, itemDto.OrderIndex); // max(3) + 1
        Assert.Equal(template.Id, itemDto.ChecklistTemplateId);
        Assert.Equal("New Document", itemDto.DocumentName);
        Assert.True(itemDto.IsRequired);

        var persisted = await db.ChecklistItems.SingleAsync(i => i.Id == itemDto.Id);
        Assert.Equal(4, persisted.OrderIndex);
        Assert.NotEmpty(items);
    }

    [Fact]
    public async Task AddItem_FirstItemOnEmptyTemplate_UsesOrderIndexOne()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var template = new ChecklistTemplate { Id = Guid.NewGuid(), Name = "Empty Template" };
        db.ChecklistTemplates.Add(template);
        await db.SaveChangesAsync();

        var dto = new CreateChecklistItemDto { DocumentName = "Only Item" };

        // Act
        var actionResult = await controller.AddItem(template.Id, dto);

        // Assert
        var created = Assert.IsType<CreatedAtActionResult>(actionResult.Result);
        var itemDto = Assert.IsType<ChecklistItemDto>(created.Value);
        Assert.Equal(1, itemDto.OrderIndex);
    }

    [Fact]
    public async Task AddItem_UsesExplicitOrderIndexWhenProvided()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (template, _) = await SeedTemplateWithItemsAsync(db, requiredCount: 1, optionalCount: 0);

        var dto = new CreateChecklistItemDto
        {
            DocumentName = "Explicit Position",
            OrderIndex = 10
        };

        // Act
        var actionResult = await controller.AddItem(template.Id, dto);

        // Assert
        var created = Assert.IsType<CreatedAtActionResult>(actionResult.Result);
        var itemDto = Assert.IsType<ChecklistItemDto>(created.Value);
        Assert.Equal(10, itemDto.OrderIndex);
    }

    [Fact]
    public async Task AddItem_RecalculatesTemplateRequiredAndOptionalCounts()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (template, _) = await SeedTemplateWithItemsAsync(db, requiredCount: 2, optionalCount: 1);

        // Act: add a required item
        var actionResult = await controller.AddItem(
            template.Id,
            new CreateChecklistItemDto { DocumentName = "Added Required", IsRequired = true });

        // Assert
        Assert.IsType<CreatedAtActionResult>(actionResult.Result);
        await db.Entry(template).ReloadAsync();
        Assert.Equal(3, template.RequiredCount);
        Assert.Equal(1, template.OptionalCount);

        // Act: add an optional item
        await controller.AddItem(
            template.Id,
            new CreateChecklistItemDto { DocumentName = "Added Optional", IsRequired = false });
        await db.Entry(template).ReloadAsync();
        Assert.Equal(3, template.RequiredCount);
        Assert.Equal(2, template.OptionalCount);
    }

    [Fact]
    public async Task AddItem_MissingTemplate_Returns404NotFound()
    {
        // Arrange
        var (_, controller) = await Task.Run(() => CreateControllerWithDb());
        var missingTemplateId = Guid.NewGuid();

        // Act
        var actionResult = await controller.AddItem(
            missingTemplateId,
            new CreateChecklistItemDto { DocumentName = "Orphan" });

        // Assert
        var notFound = Assert.IsType<NotFoundObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
    }

    [Fact]
    public async Task AddItem_InvalidModelState_Returns400BadRequest()
    {
        // Arrange
        var (_, controller) = await Task.Run(() => CreateControllerWithDb());
        controller.ModelState.AddModelError("DocumentName", "The DocumentName field is required.");

        // Act
        var actionResult = await controller.AddItem(
            Guid.NewGuid(),
            new CreateChecklistItemDto { DocumentName = "" });

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task AddItem_AsOnboardingManager_Succeeds_DocumentsMissingAuthorizeAttribute()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb(
            userRole: AppRoles.OnboardingManager, userEmail: "manager@onboardflow.com"));
        var template = new ChecklistTemplate { Id = Guid.NewGuid(), Name = "T" };
        db.ChecklistTemplates.Add(template);
        await db.SaveChangesAsync();

        // Act
        var actionResult = await controller.AddItem(
            template.Id,
            new CreateChecklistItemDto { DocumentName = "Manager Added" });

        // Assert
        // A 403 would be expected if authorization were enforced; it is not.
        Assert.IsType<CreatedAtActionResult>(actionResult.Result);
    }

    [Fact]
    public async Task AddItem_WithoutAuthenticationClaims_Succeeds_DocumentsMissing401Enforcement()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb(includeClaims: false));
        var template = new ChecklistTemplate { Id = Guid.NewGuid(), Name = "T2" };
        db.ChecklistTemplates.Add(template);
        await db.SaveChangesAsync();

        // Act
        var actionResult = await controller.AddItem(
            template.Id,
            new CreateChecklistItemDto { DocumentName = "No Auth" });

        // Assert
        // A 401 would be expected if authentication were enforced; it is not.
        Assert.IsType<CreatedAtActionResult>(actionResult.Result);
    }

    // ---------------- US-15: Remove Item ----------------

    [Fact]
    public async Task RemoveItem_ItemOnDifferentTemplate_Returns404NotFound()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (template1, items1) = await SeedTemplateWithItemsAsync(db, requiredCount: 2, optionalCount: 0);
        var (template2, items2) = await SeedTemplateWithItemsAsync(db, requiredCount: 1, optionalCount: 0);

        // Attempt to remove an item that belongs to template2 using template1's id
        var otherTemplateId = template1.Id != template2.Id ? template1.Id : template2.Id;
        var foreignItemId = items2[0].Id;

        // Act
        var actionResult = await controller.RemoveItem(otherTemplateId, foreignItemId);

        // Assert
        var notFound = Assert.IsType<NotFoundObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);

        // Item still exists on its own template
        Assert.NotNull(await db.ChecklistItems.FindAsync(foreignItemId));
    }

    [Fact]
    public async Task RemoveItem_MissingItem_Returns404NotFound()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var template = new ChecklistTemplate { Id = Guid.NewGuid(), Name = "T" };
        await SeedTemplateWithItemsAsync(db, 0, 0);

        // Act
        var actionResult = await controller.RemoveItem(template.Id, Guid.NewGuid());

        // Assert
        var notFound = Assert.IsType<NotFoundObjectResult>(actionResult);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
    }

    [Fact]
    public async Task RemoveItem_ReindexesRemainingItemsToOneToN()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (template, items) = await SeedTemplateWithItemsAsync(db, requiredCount: 2, optionalCount: 1);
        // items order: 1,2,3

        // Act: remove the item at OrderIndex 2
        var toRemove = items.First(i => i.OrderIndex == 2);
        var actionResult = await controller.RemoveItem(template.Id, toRemove.Id);

        // Assert
        Assert.IsType<NoContentResult>(actionResult);
        Assert.Null(await db.ChecklistItems.FindAsync(toRemove.Id));

        var remaining = await db.ChecklistItems
            .Where(i => i.ChecklistTemplateId == template.Id)
            .OrderBy(i => i.OrderIndex)
            .ToListAsync();
        Assert.Equal(new[] { 1, 2 }, remaining.Select(i => i.OrderIndex).ToArray());
        Assert.Equal(2, remaining.Count);
    }

    [Fact]
    public async Task RemoveItem_RecalculatesTemplateCounts()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (template, items) = await SeedTemplateWithItemsAsync(db, requiredCount: 2, optionalCount: 1);

        // Act: remove one required item
        var toRemove = items.First(i => i.OrderIndex == 1);
        var actionResult = await controller.RemoveItem(template.Id, toRemove.Id);

        // Assert
        Assert.IsType<NoContentResult>(actionResult);
        await db.Entry(template).ReloadAsync();
        Assert.Equal(1, template.RequiredCount);
        Assert.Equal(1, template.OptionalCount);
    }

    [Fact]
    public async Task RemoveItem_LastItem_LeavesTemplateWithZeroCounts()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb());
        var (template, items) = await SeedTemplateWithItemsAsync(db, requiredCount: 1, optionalCount: 0);

        // Act: remove the only item
        var actionResult = await controller.RemoveItem(template.Id, items[0].Id);

        // Assert
        Assert.IsType<NoContentResult>(actionResult);
        await db.Entry(template).ReloadAsync();
        Assert.Equal(0, template.RequiredCount);
        Assert.Equal(0, template.OptionalCount);
        Assert.Empty(await db.ChecklistItems.Where(i => i.ChecklistTemplateId == template.Id).ToListAsync());
    }

    [Fact]
    public async Task RemoveItem_WithoutAuthenticationClaims_Succeeds_DocumentsMissing401Enforcement()
    {
        // Arrange
        var (db, controller) = await Task.Run(() => CreateControllerWithDb(includeClaims: false));
        var (template, items) = await SeedTemplateWithItemsAsync(db, 1, 0);

        // Act
        var actionResult = await controller.RemoveItem(template.Id, items[0].Id);

        // Assert
        // A 401 would be expected if authentication were enforced; it is not.
        Assert.IsType<NoContentResult>(actionResult);
    }

    // ---------------- FK delete expectations (schema-level, InMemory-friendly) ----------------

    [Fact]
    public async Task Schema_ForeignKeyDeleteBehaviors_AreConfiguredAsExpected()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        await using var db = new AppDbContext(options);

        // Act / Assert: ChecklistItem -> ChecklistTemplate Cascade
        var checklistItemEntity = db.Model.FindEntityType(typeof(ChecklistItem))!;
        Assert.Equal(
            DeleteBehavior.Cascade,
            checklistItemEntity
                .GetForeignKeys()
                .Single(fk => fk.PrincipalEntityType.ClrType == typeof(ChecklistTemplate))
                .DeleteBehavior);

        // ChecklistItem -> AssignedReviewer (User) SetNull
        Assert.Equal(
            DeleteBehavior.SetNull,
            checklistItemEntity
                .GetForeignKeys()
                .Single(fk => fk.PrincipalEntityType.ClrType == typeof(User))
                .DeleteBehavior);

        // ChecklistItemApprovalStep -> ChecklistItem Cascade
        var stepEntity = db.Model.FindEntityType(typeof(ChecklistItemApprovalStep))!;
        Assert.Equal(
            DeleteBehavior.Cascade,
            stepEntity
                .GetForeignKeys()
                .Single(fk => fk.PrincipalEntityType.ClrType == typeof(ChecklistItem))
                .DeleteBehavior);
    }

    // Helpers
}