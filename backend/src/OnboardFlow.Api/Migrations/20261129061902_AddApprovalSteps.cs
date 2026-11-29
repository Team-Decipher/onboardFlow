using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnboardFlow.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddApprovalSteps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActorName",
                table: "AuditLogs",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RelatedCaseId",
                table: "AuditLogs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApprovalSteps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseChecklistItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    OnboardingCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    DocumentVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    DocumentVersionNumber = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    ReviewerId = table.Column<Guid>(type: "uuid", nullable: false),
                    SequenceOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    DueDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DecisionComment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApprovalSteps_OnboardingCaseItems_CaseChecklistItemId",
                        column: x => x.CaseChecklistItemId,
                        principalTable: "OnboardingCaseItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApprovalSteps_OnboardingCases_OnboardingCaseId",
                        column: x => x.OnboardingCaseId,
                        principalTable: "OnboardingCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApprovalSteps_Users_ReviewerId",
                        column: x => x.ReviewerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_RelatedCaseId",
                table: "AuditLogs",
                column: "RelatedCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalSteps_CaseChecklistItemId",
                table: "ApprovalSteps",
                column: "CaseChecklistItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalSteps_CaseChecklistItemId_DocumentVersionId_Sequenc~",
                table: "ApprovalSteps",
                columns: new[] { "CaseChecklistItemId", "DocumentVersionId", "SequenceOrder" },
                unique: true,
                filter: "\"Status\" = 'Pending' AND \"DocumentVersionId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalSteps_OnboardingCaseId",
                table: "ApprovalSteps",
                column: "OnboardingCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalSteps_ReviewerId_Status",
                table: "ApprovalSteps",
                columns: new[] { "ReviewerId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApprovalSteps");

            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_RelatedCaseId",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "ActorName",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "RelatedCaseId",
                table: "AuditLogs");
        }
    }
}
