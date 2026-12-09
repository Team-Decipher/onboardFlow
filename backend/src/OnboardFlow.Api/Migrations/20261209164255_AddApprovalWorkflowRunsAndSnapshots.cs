using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnboardFlow.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddApprovalWorkflowRunsAndSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ApprovalSteps_CaseChecklistItemId_DocumentVersionId_Sequenc~",
                table: "ApprovalSteps");

            migrationBuilder.AddColumn<Guid>(
                name: "ApprovalWorkflowRunId",
                table: "ApprovalSteps",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApprovalWorkflowRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseChecklistItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    OnboardingCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    DocumentVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    DocumentVersionNumber = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    TotalSteps = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalWorkflowRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflowRuns_OnboardingCaseItems_CaseChecklistItemId",
                        column: x => x.CaseChecklistItemId,
                        principalTable: "OnboardingCaseItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflowRuns_OnboardingCases_OnboardingCaseId",
                        column: x => x.OnboardingCaseId,
                        principalTable: "OnboardingCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ApprovalWorkflowRunSteps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovalWorkflowRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    SequenceOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    StepName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    ReviewerId = table.Column<Guid>(type: "uuid", nullable: false),
                    DueInDays = table.Column<int>(type: "integer", nullable: false, defaultValue: 2)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalWorkflowRunSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflowRunSteps_ApprovalWorkflowRuns_ApprovalWorkf~",
                        column: x => x.ApprovalWorkflowRunId,
                        principalTable: "ApprovalWorkflowRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflowRunSteps_Users_ReviewerId",
                        column: x => x.ReviewerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalSteps_ApprovalWorkflowRunId",
                table: "ApprovalSteps",
                column: "ApprovalWorkflowRunId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalSteps_CaseChecklistItemId_DocumentVersionId",
                table: "ApprovalSteps",
                columns: new[] { "CaseChecklistItemId", "DocumentVersionId" },
                unique: true,
                filter: "\"Status\" = 'Pending' AND \"DocumentVersionId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalSteps_CaseChecklistItemId_DocumentVersionNumber",
                table: "ApprovalSteps",
                columns: new[] { "CaseChecklistItemId", "DocumentVersionNumber" },
                unique: true,
                filter: "\"Status\" = 'Pending' AND \"DocumentVersionId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowRuns_CaseChecklistItemId_DocumentVersionId",
                table: "ApprovalWorkflowRuns",
                columns: new[] { "CaseChecklistItemId", "DocumentVersionId" },
                unique: true,
                filter: "\"DocumentVersionId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowRuns_CaseChecklistItemId_DocumentVersionNum~",
                table: "ApprovalWorkflowRuns",
                columns: new[] { "CaseChecklistItemId", "DocumentVersionNumber" },
                unique: true,
                filter: "\"DocumentVersionId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowRuns_OnboardingCaseId",
                table: "ApprovalWorkflowRuns",
                column: "OnboardingCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowRunSteps_ApprovalWorkflowRunId_SequenceOrder",
                table: "ApprovalWorkflowRunSteps",
                columns: new[] { "ApprovalWorkflowRunId", "SequenceOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowRunSteps_ReviewerId",
                table: "ApprovalWorkflowRunSteps",
                column: "ReviewerId");

            migrationBuilder.AddForeignKey(
                name: "FK_ApprovalSteps_ApprovalWorkflowRuns_ApprovalWorkflowRunId",
                table: "ApprovalSteps",
                column: "ApprovalWorkflowRunId",
                principalTable: "ApprovalWorkflowRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ApprovalSteps_ApprovalWorkflowRuns_ApprovalWorkflowRunId",
                table: "ApprovalSteps");

            migrationBuilder.DropTable(
                name: "ApprovalWorkflowRunSteps");

            migrationBuilder.DropTable(
                name: "ApprovalWorkflowRuns");

            migrationBuilder.DropIndex(
                name: "IX_ApprovalSteps_ApprovalWorkflowRunId",
                table: "ApprovalSteps");

            migrationBuilder.DropIndex(
                name: "IX_ApprovalSteps_CaseChecklistItemId_DocumentVersionId",
                table: "ApprovalSteps");

            migrationBuilder.DropIndex(
                name: "IX_ApprovalSteps_CaseChecklistItemId_DocumentVersionNumber",
                table: "ApprovalSteps");

            migrationBuilder.DropColumn(
                name: "ApprovalWorkflowRunId",
                table: "ApprovalSteps");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalSteps_CaseChecklistItemId_DocumentVersionId_Sequenc~",
                table: "ApprovalSteps",
                columns: new[] { "CaseChecklistItemId", "DocumentVersionId", "SequenceOrder" },
                unique: true,
                filter: "\"Status\" = 'Pending' AND \"DocumentVersionId\" IS NOT NULL");
        }
    }
}
