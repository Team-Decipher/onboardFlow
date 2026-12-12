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
using OnboardFlow.Api.Modules.Documents.Contracts;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests;

public class ClientOwnCaseQueryTests
{
    private sealed class StubDocumentReader : IDocumentReader
    {
        private readonly IReadOnlyList<DocumentMetadataDto> _docs;

        public StubDocumentReader(IReadOnlyList<DocumentMetadataDto> docs)
        {
            _docs = docs;
        }

        public Task<DocumentMetadataDto?> GetDocumentForItemAsync(
            Guid caseId,
            Guid checklistItemId,
            System.Threading.CancellationToken ct = default)
            => Task.FromResult(_docs.FirstOrDefault(d => d.ChecklistItemId == checklistItemId));

        public Task<IReadOnlyList<DocumentMetadataDto>> GetDocumentsForCaseAsync(
            Guid caseId,
            System.Threading.CancellationToken ct = default)
            => Task.FromResult(_docs);

        public Task<IReadOnlyDictionary<Guid, DocumentMetadataDto>> GetDocumentsByIdsAsync(
            IEnumerable<Guid> documentIds,
            System.Threading.CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<Guid, DocumentMetadataDto>>(
                _docs.ToDictionary(d => d.DocumentId));

        public Task<IReadOnlyDictionary<Guid, DocumentMetadataDto>> GetDocumentVersionsByIdsAsync(
            IEnumerable<Guid> versionIds,
            System.Threading.CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<Guid, DocumentMetadataDto>>(
                new Dictionary<Guid, DocumentMetadataDto>());
    }

    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static CasesController CreateClientController(
        AppDbContext db,
        Guid userId,
        Guid? jwtClientIdClaim = null,
        string claimName = "clientId",
        IDocumentReader? documentReader = null)
    {
        var repo = new CaseRepository(db);
        var service = new CaseQueryService(repo, documentReader);
        var controller = new CasesController(service);

        var claims = new List<Claim>
        {
            new("userId", userId.ToString()),
            new(ClaimTypes.Role, AppRoles.Client),
            new("role", AppRoles.Client)
        };

        if (jwtClientIdClaim.HasValue)
        {
            claims.Add(new Claim(claimName, jwtClientIdClaim.Value.ToString()));
        }

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"))
            }
        };

        return controller;
    }

    private static async Task<(OnboardingCase caseA, OnboardingCase caseB, User clientUserA, Guid approvedItemId, Guid rejectedItemId)>
        SeedTwoClientCasesAsync(AppDbContext db)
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

        var clientUserA = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Jordan Lee",
            Email = "jordan@aurelia.com",
            Role = AppRoles.Client,
            ClientOrganisationId = orgA.Id,
            IsActive = true
        };

        db.ChecklistTemplates.Add(template);
        db.ClientTypes.Add(clientType);
        db.Users.AddRange(owner, reviewer, clientUserA);
        db.ClientOrganisations.AddRange(orgA, orgB);

        var approvedItemId = Guid.NewGuid();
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
                    Id = approvedItemId,
                    DocumentName = "Company registration",
                    IsRequired = true,
                    OrderIndex = 1,
                    Status = OnboardingItemStatuses.InReview,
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
            DocumentVersionNumber = 1,
            Status = ApprovalStepStatus.Rejected,
            DecisionComment = "The tax reference is not legible."
        });
        db.ApprovalSteps.Add(new ApprovalStep
        {
            Id = Guid.NewGuid(),
            OnboardingCaseId = caseA.Id,
            CaseChecklistItemId = approvedItemId,
            ReviewerId = reviewer.Id,
            SequenceOrder = 1,
            DocumentVersionNumber = 1,
            Status = ApprovalStepStatus.Approved
        });

        await db.SaveChangesAsync();
        return (caseA, caseB, clientUserA, approvedItemId, rejectedItemId);
    }

    [Fact]
    public async Task GetMyCase_ReturnsOnlyOwnClientCaseWithStatusAndChecklist_FromDbMembership()
    {
        using var db = CreateDb();
        var (caseA, _, clientUserA, _, _) = await SeedTwoClientCasesAsync(db);
        var controller = CreateClientController(db, clientUserA.Id, caseA.ClientOrganisationId);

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
        using var db = CreateDb();
        var (caseA, _, clientUserA, _, _) = await SeedTwoClientCasesAsync(db);
        var controller = CreateClientController(db, clientUserA.Id, caseA.ClientOrganisationId, "clientOrganisationId");

        var result = await controller.GetMyCases();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<CaseSummaryDto>>(ok.Value).ToList();
        Assert.Single(items);
        Assert.Equal(caseA.ClientOrganisationId, items[0].ClientOrganisationId);
        Assert.Equal("CASE-2026-0142", items[0].CaseReference);
    }

    [Fact]
    public async Task GetMyCase_ReturnsForbidden_WhenClientHasNoOrganisationInDb()
    {
        using var db = CreateDb();
        var (_, _, clientUserA, _, _) = await SeedTwoClientCasesAsync(db);
        clientUserA.ClientOrganisationId = null;
        await db.SaveChangesAsync();

        // Even if JWT still carries a stale clientId claim, DB membership denies access
        var controller = CreateClientController(db, clientUserA.Id, Guid.NewGuid());

        var result = await controller.GetMyCase();

        var forbidden = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task GetCaseById_DeniesStaleJwtOrganisation_AndUpdatesMyCase_WhenClientOrganisationChangesAfterSignIn()
    {
        using var db = CreateDb();
        var (caseA, caseB, clientUserA, _, _) = await SeedTwoClientCasesAsync(db);

        // Token was issued while client belonged to Org A
        var controller = CreateClientController(db, clientUserA.Id, caseA.ClientOrganisationId);

        // Admin reassigns client user to Org B after sign-in
        clientUserA.ClientOrganisationId = caseB.ClientOrganisationId;
        await db.SaveChangesAsync();

        // Requesting Org A's case with the stale JWT must return 403 Forbidden
        var staleResult = await controller.GetCaseById(caseA.Id.ToString());
        var forbidden = Assert.IsType<ObjectResult>(staleResult.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);

        // Requesting /api/cases/my resolves the updated DB organisation (Org B)
        var myResult = await controller.GetMyCase();
        var ok = Assert.IsType<OkObjectResult>(myResult.Result);
        var detail = Assert.IsType<CaseDetailDto>(ok.Value);
        Assert.Equal(caseB.Id, detail.Id);
        Assert.Equal(caseB.ClientOrganisationId, detail.ClientOrganisationId);
    }

    [Fact]
    public async Task GetCaseById_ReturnsForbidden_WhenClientRequestsAnotherClientsCase()
    {
        using var db = CreateDb();
        var (caseA, caseB, clientUserA, _, _) = await SeedTwoClientCasesAsync(db);
        var controller = CreateClientController(db, clientUserA.Id, caseA.ClientOrganisationId);

        var result = await controller.GetCaseById(caseB.Id.ToString());

        var forbidden = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task GetCaseById_ReturnsOk_WhenClientRequestsOwnCase()
    {
        using var db = CreateDb();
        var (caseA, _, clientUserA, _, _) = await SeedTwoClientCasesAsync(db);
        var controller = CreateClientController(db, clientUserA.Id, caseA.ClientOrganisationId);

        var result = await controller.GetCaseById(caseA.Id.ToString());

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<CaseDetailDto>(ok.Value);
        Assert.Equal(caseA.Id, detail.Id);
        Assert.Equal("CASE-2026-0142", detail.CaseReference);
    }

    [Fact]
    public async Task GetMyCase_ExcludesStaffOnlyAndUnrelatedAuditEntries_AndLimitsFeedbackToCurrentVersionRejection()
    {
        using var db = CreateDb();
        var (caseA, caseB, clientUserA, approvedItemId, rejectedItemId) = await SeedTwoClientCasesAsync(db);

        // Staff-only internal audit entries on Case A
        db.AuditLogs.AddRange(
            new AuditEntry
            {
                Action = "REVIEWER_REASSIGNED",
                ActorName = "Maya Chen",
                RelatedCaseId = caseA.Id,
                TargetEntity = "ApprovalStep",
                TargetId = Guid.NewGuid().ToString(),
                Details = "Internal: reassigned Rowan Ellis to Amara Silva due to PTO",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-5)
            },
            new AuditEntry
            {
                Action = "Document routed to reviewer",
                ActorName = "Maya Chen",
                RelatedCaseId = caseA.Id,
                TargetEntity = "OnboardingCase",
                TargetId = caseA.Id.ToString(),
                Details = "Internal routing note",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-4)
            },
            // Unrelated audit entry on Case B whose Details text mentions Case A's ReferenceCode
            new AuditEntry
            {
                Action = "DocumentApproved",
                ActorName = "Admin",
                RelatedCaseId = caseB.Id,
                TargetEntity = "OnboardingCase",
                TargetId = caseB.Id.ToString(),
                Details = "Related to CASE-2026-0142 in free text only",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-3)
            },
            // Client-visible audit entry on Case A
            new AuditEntry
            {
                Action = "DocumentApproved",
                ActorName = "Rowan Ellis",
                RelatedCaseId = caseA.Id,
                TargetEntity = "ApprovalStep",
                TargetId = db.ApprovalSteps.Single(s => s.CaseChecklistItemId == approvedItemId).Id.ToString(),
                Details = "Approved 'Company registration' (step 1); checklist status is 'In review'. Comment: internal reviewer note",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-2)
            },
            new AuditEntry
            {
                Action = "Document approved — final step",
                ActorName = "Rowan Ellis",
                RelatedCaseId = caseA.Id,
                TargetEntity = "OnboardingCase",
                TargetId = caseA.Id.ToString(),
                Details = "Final staff-only approval note",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-1)
            },
            new AuditEntry
            {
                Action = "Document rejected",
                ActorName = "Rowan Ellis",
                RelatedCaseId = caseA.Id,
                TargetEntity = "OnboardingCase",
                TargetId = caseA.Id.ToString(),
                Details = "Staff-only rejection note",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-3)
            },
            new AuditEntry
            {
                Action = "DocumentRejected",
                ActorName = "Rowan Ellis",
                RelatedCaseId = caseA.Id,
                TargetEntity = "ApprovalStep",
                TargetId = Guid.NewGuid().ToString(),
                Details = "Staff-only rejection comment",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-3).AddSeconds(-1)
            },
            new AuditEntry
            {
                Action = "DOCUMENT_REJECTED",
                ActorName = "Rowan Ellis",
                RelatedCaseId = caseA.Id,
                TargetEntity = "ApprovalStep",
                TargetId = Guid.NewGuid().ToString(),
                Details = "Another private rejection comment",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-3).AddSeconds(-2)
            },
            new AuditEntry
            {
                Action = "DocumentReturnedForCorrection",
                ActorName = "Rowan Ellis",
                RelatedCaseId = caseA.Id,
                TargetEntity = "OnboardingCase",
                TargetId = caseA.Id.ToString(),
                Details = "Internal correction details",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-4)
            },
            new AuditEntry
            {
                Action = "CaseCompleted",
                ActorName = "System",
                RelatedCaseId = caseA.Id,
                TargetEntity = "OnboardingCase",
                TargetId = caseA.Id.ToString(),
                Details = "Internal finalization details",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-5)
            }
        );

        // Current document version for rejectedItemId is v2 (no rejection step on v2 yet, only v1 was rejected)
        var docReader = new StubDocumentReader(new[]
        {
            new DocumentMetadataDto(
                DocumentId: Guid.NewGuid(),
                CaseId: caseA.Id,
                ChecklistItemId: approvedItemId,
                CurrentVersionNumber: 1,
                FileName: "company-reg.pdf",
                ContentType: "application/pdf",
                SizeBytes: 1024,
                UploadedAt: DateTime.UtcNow,
                UploadedBy: clientUserA.Id,
                CurrentVersionId: Guid.NewGuid()),
            new DocumentMetadataDto(
                DocumentId: Guid.NewGuid(),
                CaseId: caseA.Id,
                ChecklistItemId: rejectedItemId,
                CurrentVersionNumber: 2,
                FileName: "tax-cert-v2.pdf",
                ContentType: "application/pdf",
                SizeBytes: 2048,
                UploadedAt: DateTime.UtcNow,
                UploadedBy: clientUserA.Id,
                CurrentVersionId: Guid.NewGuid())
        });

        await db.SaveChangesAsync();

        var controller = CreateClientController(db, clientUserA.Id, caseA.ClientOrganisationId, documentReader: docReader);
        var result = await controller.GetMyCase();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<CaseDetailDto>(ok.Value);

        // Client-visible events use safe descriptions that distinguish progress and outcomes.
        var intermediateApproval = Assert.Single(detail.TimelineEvents.Where(e => e.Title == "Approval step completed"));
        Assert.Equal("Document moved to the next approval stage.", intermediateApproval.Description);
        Assert.DoesNotContain("accept", intermediateApproval.Description, StringComparison.OrdinalIgnoreCase);

        var finalApproval = Assert.Single(detail.TimelineEvents.Where(e => e.Title == "Required document accepted"));
        Assert.Equal("All approval steps completed.", finalApproval.Description);

        var rejectionEvents = detail.TimelineEvents
            .Where(e => e.Description == "A reviewer requested corrections to this document.")
            .ToList();
        Assert.Equal(3, rejectionEvents.Count);
        Assert.Contains(detail.TimelineEvents, e =>
            e.Title == "Correction requested" &&
            e.Description == "Document returned for correction");
        Assert.Contains(detail.TimelineEvents, e =>
            e.Title == "Case completed" &&
            e.Description == "All required documents approved");
        Assert.DoesNotContain(detail.TimelineEvents, e =>
            e.Description.Contains("Internal", StringComparison.OrdinalIgnoreCase) ||
            e.Description.Contains("staff-only", StringComparison.OrdinalIgnoreCase) ||
            e.Description.Contains("private", StringComparison.OrdinalIgnoreCase));

        // Feedback from v1 must not bleed onto v2
        var rejectedItem = detail.ChecklistItems.Single(i => i.Id == rejectedItemId);
        Assert.Equal(2, rejectedItem.CurrentVersionNumber);
        Assert.Null(rejectedItem.RejectionComment);
    }

    [Fact]
    public async Task GetMyCase_FiltersClientVisibleEventsBeforeTakingLatestTwenty()
    {
        using var db = CreateDb();
        var (caseA, _, clientUserA, _, _) = await SeedTwoClientCasesAsync(db);

        db.AuditLogs.Add(new AuditEntry
        {
            Action = "DocumentApproved",
            RelatedCaseId = caseA.Id,
            TargetEntity = "OnboardingCase",
            TargetId = caseA.Id.ToString(),
            Details = "Safe mapping must replace this internal detail",
            TimestampUtc = DateTime.UtcNow.AddMinutes(-30)
        });

        for (var i = 0; i < 20; i++)
        {
            db.AuditLogs.Add(new AuditEntry
            {
                Action = $"STAFF_ONLY_{i}",
                RelatedCaseId = caseA.Id,
                TargetEntity = "OnboardingCase",
                TargetId = caseA.Id.ToString(),
                Details = "Internal staff event",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-i)
            });
        }

        await db.SaveChangesAsync();

        var controller = CreateClientController(db, clientUserA.Id, caseA.ClientOrganisationId);
        var result = await controller.GetMyCase();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<CaseDetailDto>(ok.Value);
        var timelineEvent = Assert.Single(detail.TimelineEvents);
        Assert.Equal("Approval step completed", timelineEvent.Title);
        Assert.Equal("Document moved to the next approval stage.", timelineEvent.Description);
    }

    [Theory]
    [InlineData("DocumentApproved")]
    [InlineData("DOCUMENT_APPROVED")]
    public async Task GetMyCase_MapsTerminalSingleStepApprovalToClientSafeAcceptance(string action)
    {
        using var db = CreateDb();
        var (caseA, _, clientUserA, approvedItemId, _) = await SeedTwoClientCasesAsync(db);
        var approvalStepId = Guid.NewGuid();
        caseA.Items.Single(item => item.Id == approvedItemId).Status = OnboardingItemStatuses.Approved;

        db.ApprovalSteps.Add(new ApprovalStep
        {
            Id = approvalStepId,
            OnboardingCaseId = caseA.Id,
            CaseChecklistItemId = approvedItemId,
            ReviewerId = db.Users.Single(user => user.Role == AppRoles.Reviewer).Id,
            SequenceOrder = 1,
            DocumentVersionNumber = 1,
            Status = ApprovalStepStatus.Approved
        });
        db.AuditLogs.Add(new AuditEntry
        {
            Action = action,
            RelatedCaseId = caseA.Id,
            TargetEntity = "ApprovalStep",
            TargetId = approvalStepId.ToString(),
            Details = "Approved 'Company registration' (step 1); checklist status is 'Approved'. Comment: internal note",
            TimestampUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var controller = CreateClientController(db, clientUserA.Id, caseA.ClientOrganisationId);
        var result = await controller.GetMyCase();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var detail = Assert.IsType<CaseDetailDto>(ok.Value);
        var timelineEvent = Assert.Single(detail.TimelineEvents);
        Assert.Equal("Required document accepted", timelineEvent.Title);
        Assert.Equal("All approval steps completed.", timelineEvent.Description);
        Assert.DoesNotContain("internal note", timelineEvent.Description, StringComparison.OrdinalIgnoreCase);
    }
}
