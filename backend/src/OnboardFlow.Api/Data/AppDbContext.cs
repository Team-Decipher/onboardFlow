using System;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Onboarding.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using Organisation = OnboardFlow.Api.Models.ClientOrganisation;
using UserClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;

namespace OnboardFlow.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    // Routing and deletion serialize on the case and item before reading submission state.
    internal async Task LockCaseAndItemAsync(Guid caseId, Guid itemId, CancellationToken ct)
    {
        if (!Database.IsNpgsql()) return;
        await Database.ExecuteSqlInterpolatedAsync(
            $"""SELECT "Id" FROM "OnboardingCases" WHERE "Id" = {caseId} FOR UPDATE""", ct);
        await Database.ExecuteSqlInterpolatedAsync(
            $"""SELECT "Id" FROM "OnboardingCaseItems" WHERE "Id" = {itemId} AND "OnboardingCaseId" = {caseId} FOR UPDATE""", ct);
    }

    public DbSet<DbHealthCheck> HealthChecks => Set<DbHealthCheck>();
    public DbSet<User> Users => Set<User>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<UserClientOrganisation> ClientOrganisations => Set<UserClientOrganisation>();
    public DbSet<AuditEntry> AuditLogs => Set<AuditEntry>();
    public DbSet<ClientType> ClientTypes => Set<ClientType>();
    public DbSet<ChecklistTemplate> ChecklistTemplates => Set<ChecklistTemplate>();
    public DbSet<ChecklistItem> ChecklistItems => Set<ChecklistItem>();
    public DbSet<ChecklistItemApprovalStep> ChecklistItemApprovalSteps => Set<ChecklistItemApprovalStep>();
    public DbSet<OnboardingCase> OnboardingCases => Set<OnboardingCase>();
    public DbSet<OnboardingCaseItem> OnboardingCaseItems => Set<OnboardingCaseItem>();
    public DbSet<ApprovalStep> ApprovalSteps => Set<ApprovalStep>();
    public DbSet<ApprovalWorkflowRun> ApprovalWorkflowRuns => Set<ApprovalWorkflowRun>();
    public DbSet<ApprovalWorkflowRunStep> ApprovalWorkflowRunSteps => Set<ApprovalWorkflowRunStep>();
    public DbSet<ApprovalAction> ApprovalActions => Set<ApprovalAction>();
    public DbSet<Organisation> Organisations => Set<Organisation>();
    public DbSet<LinkedCase> LinkedCases => Set<LinkedCase>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // User configuration
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users");
            entity.HasKey(u => u.Id);
            entity.HasIndex(u => u.Email).IsUnique();
            entity.Property(u => u.Email).IsRequired().HasMaxLength(256);
            entity.Property(u => u.FullName).IsRequired().HasMaxLength(256);
            entity.Property(u => u.Role).IsRequired().HasMaxLength(64);
            entity.Property(u => u.IsActive).HasDefaultValue(true);
            entity.Property(u => u.SecurityStamp).HasMaxLength(64);

            entity.HasOne(u => u.ClientOrganisation)
                  .WithMany(o => o.Users)
                  .HasForeignKey(u => u.ClientOrganisationId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // PasswordResetToken configuration
        modelBuilder.Entity<PasswordResetToken>(entity =>
        {
            entity.ToTable("PasswordResetTokens");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.TokenHash).IsRequired().HasMaxLength(64);
            entity.HasIndex(t => t.TokenHash).IsUnique();
            entity.HasIndex(t => t.UserId);
            entity.Property(t => t.RequestedByAdminId).HasMaxLength(128);

            entity.HasOne(t => t.User)
                  .WithMany()
                  .HasForeignKey(t => t.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // ClientOrganisation configuration
        modelBuilder.Entity<UserClientOrganisation>(entity =>
        {
            entity.ToTable("ClientOrganisations");
            entity.HasKey(o => o.Id);
            entity.Property(o => o.Name).IsRequired().HasMaxLength(256);
            entity.Property(o => o.Category).IsRequired().HasMaxLength(64);
        });

        // AuditEntry configuration
        modelBuilder.Entity<AuditEntry>(entity =>
        {
            entity.ToTable("AuditLogs");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Action).IsRequired().HasMaxLength(128);
            entity.Property(a => a.ActorName).HasMaxLength(256);
            entity.HasIndex(a => a.TimestampUtc);
            entity.HasIndex(a => a.RelatedCaseId);
        });

        // ClientType configuration
        modelBuilder.Entity<ClientType>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.CreatedBy).HasMaxLength(100);

            entity.HasOne(e => e.DefaultChecklistTemplate)
                  .WithMany(t => t.ClientTypes)
                  .HasForeignKey(e => e.DefaultChecklistTemplateId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // ChecklistTemplate configuration
        modelBuilder.Entity<ChecklistTemplate>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(150);
            entity.Property(e => e.Version).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.CreatedBy).HasMaxLength(100);
        });

        // ChecklistItem configuration
        modelBuilder.Entity<ChecklistItem>(entity =>
        {
            entity.ToTable("ChecklistItems");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.DocumentName).IsRequired().HasMaxLength(256);
            entity.Property(e => e.IsRequired).HasDefaultValue(true);
            entity.Property(e => e.OrderIndex).HasDefaultValue(1);
            entity.Property(e => e.CreatedBy).HasMaxLength(100);

            entity.HasOne(e => e.ChecklistTemplate)
                  .WithMany(t => t.Items)
                  .HasForeignKey(e => e.ChecklistTemplateId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.AssignedReviewer)
                  .WithMany()
                  .HasForeignKey(e => e.AssignedReviewerId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => e.ChecklistTemplateId);
            entity.HasIndex(e => new { e.ChecklistTemplateId, e.OrderIndex });
        });

        // ChecklistItemApprovalStep configuration (US-32)
        modelBuilder.Entity<ChecklistItemApprovalStep>(entity =>
        {
            entity.ToTable("ChecklistItemApprovalSteps");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SequenceOrder).IsRequired().HasDefaultValue(1);
            entity.Property(e => e.StepName).IsRequired().HasMaxLength(150);
            entity.Property(e => e.DueInDays).IsRequired().HasDefaultValue(2);

            entity.HasOne(e => e.ChecklistItem)
                  .WithMany(i => i.ApprovalSteps)
                  .HasForeignKey(e => e.ChecklistItemId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Reviewer)
                  .WithMany()
                  .HasForeignKey(e => e.ReviewerId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(e => new { e.ChecklistItemId, e.SequenceOrder }).IsUnique();
            entity.HasIndex(e => e.ReviewerId);
        });

        // OnboardingCase configuration
        modelBuilder.Entity<OnboardingCase>(entity =>
        {
            entity.ToTable("OnboardingCases");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.ReferenceCode).IsRequired().HasMaxLength(50);
            entity.HasIndex(c => c.ReferenceCode).IsUnique();
            entity.Property(c => c.Status).IsRequired().HasMaxLength(50);
            entity.Property(c => c.CreatedBy).HasMaxLength(100);

            entity.HasOne(c => c.ClientOrganisation)
                  .WithMany()
                  .HasForeignKey(c => c.ClientOrganisationId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.ClientType)
                  .WithMany()
                  .HasForeignKey(c => c.ClientTypeId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.OwnerUser)
                  .WithMany()
                  .HasForeignKey(c => c.OwnerUserId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // OnboardingCaseItem configuration
        modelBuilder.Entity<OnboardingCaseItem>(entity =>
        {
            entity.ToTable("OnboardingCaseItems");
            entity.HasKey(i => i.Id);
            entity.Property(i => i.DocumentName).IsRequired().HasMaxLength(256);
            entity.Property(i => i.Status).IsRequired().HasMaxLength(50);
            entity.Property(i => i.ReviewerName).HasMaxLength(100);
            entity.Property(i => i.UploadedFileName).HasMaxLength(256);

            entity.HasOne(i => i.OnboardingCase)
                  .WithMany(c => c.Items)
                  .HasForeignKey(i => i.OnboardingCaseId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(i => i.ChecklistItem)
                  .WithMany()
                  .HasForeignKey(i => i.ChecklistItemId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(i => i.AssignedReviewer)
                  .WithMany()
                  .HasForeignKey(i => i.AssignedReviewerId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(i => i.OnboardingCaseId);
            entity.HasIndex(i => i.ChecklistItemId);
        });

        // ApprovalStep configuration (US-26+)
        modelBuilder.Entity<ApprovalStep>(entity =>
        {
            entity.ToTable("ApprovalSteps");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.SequenceOrder).HasDefaultValue(1);
            entity.Property(s => s.TotalSteps).HasDefaultValue(1);
            entity.Property(s => s.StepName).IsRequired().HasMaxLength(150).HasDefaultValue(string.Empty);
            entity.Property(s => s.DocumentVersionNumber).HasDefaultValue(1);
            entity.Property(s => s.Status)
                  .HasConversion<string>()
                  .HasMaxLength(50)
                  .IsRequired();
            entity.Property(s => s.DecisionComment).HasMaxLength(2000);
            entity.Property(s => s.RowVersion)
                  .IsConcurrencyToken()
                  .HasDefaultValueSql("gen_random_uuid()");

            entity.HasOne(s => s.CaseChecklistItem)
                  .WithMany()
                  .HasForeignKey(s => s.CaseChecklistItemId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(s => s.OnboardingCase)
                  .WithMany()
                  .HasForeignKey(s => s.OnboardingCaseId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(s => s.ApprovalWorkflowRun)
                  .WithMany(r => r.Steps)
                  .HasForeignKey(s => s.ApprovalWorkflowRunId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(s => s.Reviewer)
                  .WithMany()
                  .HasForeignKey(s => s.ReviewerId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<User>()
                  .WithMany()
                  .HasForeignKey(s => s.ApprovedByUserId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(s => s.CaseChecklistItemId);
            entity.HasIndex(s => s.OnboardingCaseId);
            entity.HasIndex(s => s.ApprovalWorkflowRunId);
            entity.HasIndex(s => new { s.ReviewerId, s.Status });
            entity.HasIndex(s => new { s.CaseChecklistItemId, s.DocumentVersionId })
                  .IsUnique()
                  .HasFilter("\"Status\" = 'Pending' AND \"DocumentVersionId\" IS NOT NULL");
            entity.HasIndex(s => new { s.CaseChecklistItemId, s.DocumentVersionNumber })
                  .IsUnique()
                  .HasFilter("\"Status\" = 'Pending' AND \"DocumentVersionId\" IS NULL");
        });

        // ApprovalWorkflowRun configuration (US-32 pinned snapshot & version idempotency)
        modelBuilder.Entity<ApprovalWorkflowRun>(entity =>
        {
            entity.ToTable("ApprovalWorkflowRuns");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.DocumentVersionNumber).HasDefaultValue(1);
            entity.Property(r => r.TotalSteps).HasDefaultValue(1);

            entity.HasOne(r => r.CaseChecklistItem)
                  .WithMany()
                  .HasForeignKey(r => r.CaseChecklistItemId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.OnboardingCase)
                  .WithMany()
                  .HasForeignKey(r => r.OnboardingCaseId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(r => r.OnboardingCaseId);
            entity.HasIndex(r => new { r.CaseChecklistItemId, r.DocumentVersionId })
                  .IsUnique()
                  .HasFilter("\"DocumentVersionId\" IS NOT NULL");
            entity.HasIndex(r => new { r.CaseChecklistItemId, r.DocumentVersionNumber })
                  .IsUnique()
                  .HasFilter("\"DocumentVersionId\" IS NULL");
        });

        // ApprovalWorkflowRunStep configuration (US-32 immutable stage snapshots)
        modelBuilder.Entity<ApprovalWorkflowRunStep>(entity =>
        {
            entity.ToTable("ApprovalWorkflowRunSteps");
            entity.HasKey(rs => rs.Id);
            entity.Property(rs => rs.SequenceOrder).IsRequired().HasDefaultValue(1);
            entity.Property(rs => rs.StepName).IsRequired().HasMaxLength(150);
            entity.Property(rs => rs.DueInDays).IsRequired().HasDefaultValue(2);

            entity.HasOne(rs => rs.ApprovalWorkflowRun)
                  .WithMany(r => r.SnapshotSteps)
                  .HasForeignKey(rs => rs.ApprovalWorkflowRunId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(rs => rs.Reviewer)
                  .WithMany()
                  .HasForeignKey(rs => rs.ReviewerId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(rs => new { rs.ApprovalWorkflowRunId, rs.SequenceOrder }).IsUnique();
            entity.HasIndex(rs => rs.ReviewerId);
        });

        // ApprovalAction configuration (US-32)
        modelBuilder.Entity<ApprovalAction>(entity =>
        {
            entity.ToTable("ApprovalActions");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Decision)
                  .HasConversion<string>()
                  .HasMaxLength(50)
                  .IsRequired();
            entity.Property(a => a.Comment).HasMaxLength(2000);

            entity.HasOne(a => a.ApprovalStep)
                  .WithMany(s => s.Actions)
                  .HasForeignKey(a => a.ApprovalStepId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(a => a.DecidedByUser)
                  .WithMany()
                  .HasForeignKey(a => a.DecidedByUserId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(a => a.ApprovalStepId);
            entity.HasIndex(a => a.DocumentVersionId);
            entity.HasIndex(a => a.DecidedByUserId);
            entity.HasIndex(a => a.DecidedAtUtc);
        });

        // Seed initial templates and client types matching Figma design
        var templateEnterpriseId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var templateSmeId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var templatePartnerId = Guid.Parse("33333333-3333-3333-3333-333333333333");

        var seedCreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        modelBuilder.Entity<ChecklistTemplate>().HasData(
            new ChecklistTemplate
            {
                Id = templateEnterpriseId,
                Name = "Enterprise onboarding",
                Version = "v3",
                Description = "Complete enterprise compliance, financial verification and multi-stage executive signoff.",
                RequiredCount = 6,
                OptionalCount = 2,
                CreatedAtUtc = seedCreatedAt,
                CreatedBy = "System administrator"
            },
            new ChecklistTemplate
            {
                Id = templateSmeId,
                Name = "SME onboarding",
                Version = "v2",
                Description = "A streamlined verification pack designed for small and medium tier operations.",
                RequiredCount = 4,
                OptionalCount = 1,
                CreatedAtUtc = seedCreatedAt,
                CreatedBy = "System administrator"
            },
            new ChecklistTemplate
            {
                Id = templatePartnerId,
                Name = "Partner onboarding",
                Version = "v1",
                Description = "Partner governance agreements and channel accreditation verification.",
                RequiredCount = 5,
                OptionalCount = 1,
                CreatedAtUtc = seedCreatedAt,
                CreatedBy = "System administrator"
            }
        );

        modelBuilder.Entity<ClientType>().HasData(
            new ClientType
            {
                Id = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                Name = "Enterprise",
                Description = "Larger organisations with extended compliance requirements.",
                DefaultChecklistTemplateId = templateEnterpriseId,
                CreatedAtUtc = seedCreatedAt,
                CreatedBy = "System administrator"
            },
            new ClientType
            {
                Id = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
                Name = "SME",
                Description = "A focused checklist for small and medium businesses.",
                DefaultChecklistTemplateId = templateSmeId,
                CreatedAtUtc = seedCreatedAt,
                CreatedBy = "System administrator"
            },
            new ClientType
            {
                Id = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"),
                Name = "Partner",
                Description = "Agreement-led onboarding for partner organisations.",
                DefaultChecklistTemplateId = templatePartnerId,
                CreatedAtUtc = seedCreatedAt,
                CreatedBy = "System administrator"
            }
        );
        modelBuilder.Entity<Organisation>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.ClientCode).IsUnique();
            entity.Property(e => e.ClientCode).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.City).HasMaxLength(100);
            entity.Property(e => e.ClientType).IsRequired().HasMaxLength(50);
            entity.Property(e => e.PrimaryContact).IsRequired().HasMaxLength(200);
            entity.Property(e => e.ContactEmail).IsRequired().HasMaxLength(200);
            entity.Property(e => e.PhoneNumber).HasMaxLength(50);
            entity.Property(e => e.BusinessRegistrationNumber).HasMaxLength(100);
            entity.Property(e => e.BusinessAddress).HasMaxLength(500);
            entity.Property(e => e.CasesSummary).HasMaxLength(100);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(50);

            entity.HasMany(e => e.LinkedCases)
                  .WithOne()
                  .HasForeignKey(c => c.OrganisationId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LinkedCase>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.CaseNumber).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(250);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ReviewerName).HasMaxLength(200);
        });
    }
}

public class DbHealthCheck
{
    public int Id { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
