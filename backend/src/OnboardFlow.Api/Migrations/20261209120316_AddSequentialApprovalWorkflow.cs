using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnboardFlow.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSequentialApprovalWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ChecklistItemId",
                table: "OnboardingCaseItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RowVersion",
                table: "ApprovalSteps",
                type: "uuid",
                nullable: false,
                defaultValueSql: "gen_random_uuid()");

            migrationBuilder.AddColumn<string>(
                name: "StepName",
                table: "ApprovalSteps",
                type: "character varying(150)",
                maxLength: 150,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "TotalSteps",
                table: "ApprovalSteps",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "ApprovalActions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovalStepId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Decision = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalActions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApprovalActions_ApprovalSteps_ApprovalStepId",
                        column: x => x.ApprovalStepId,
                        principalTable: "ApprovalSteps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApprovalActions_Users_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChecklistItemApprovalSteps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChecklistItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    SequenceOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    StepName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    ReviewerId = table.Column<Guid>(type: "uuid", nullable: false),
                    DueInDays = table.Column<int>(type: "integer", nullable: false, defaultValue: 2),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChecklistItemApprovalSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChecklistItemApprovalSteps_ChecklistItems_ChecklistItemId",
                        column: x => x.ChecklistItemId,
                        principalTable: "ChecklistItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChecklistItemApprovalSteps_Users_ReviewerId",
                        column: x => x.ReviewerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OnboardingCaseItems_ChecklistItemId",
                table: "OnboardingCaseItems",
                column: "ChecklistItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalActions_ApprovalStepId",
                table: "ApprovalActions",
                column: "ApprovalStepId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalActions_DecidedAtUtc",
                table: "ApprovalActions",
                column: "DecidedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalActions_DecidedByUserId",
                table: "ApprovalActions",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalActions_DocumentVersionId",
                table: "ApprovalActions",
                column: "DocumentVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_ChecklistItemApprovalSteps_ChecklistItemId_SequenceOrder",
                table: "ChecklistItemApprovalSteps",
                columns: new[] { "ChecklistItemId", "SequenceOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChecklistItemApprovalSteps_ReviewerId",
                table: "ChecklistItemApprovalSteps",
                column: "ReviewerId");

            migrationBuilder.AddForeignKey(
                name: "FK_OnboardingCaseItems_ChecklistItems_ChecklistItemId",
                table: "OnboardingCaseItems",
                column: "ChecklistItemId",
                principalTable: "ChecklistItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OnboardingCaseItems_ChecklistItems_ChecklistItemId",
                table: "OnboardingCaseItems");

            migrationBuilder.DropTable(
                name: "ApprovalActions");

            migrationBuilder.DropTable(
                name: "ChecklistItemApprovalSteps");

            migrationBuilder.DropIndex(
                name: "IX_OnboardingCaseItems_ChecklistItemId",
                table: "OnboardingCaseItems");

            migrationBuilder.DropColumn(
                name: "ChecklistItemId",
                table: "OnboardingCaseItems");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "ApprovalSteps");

            migrationBuilder.DropColumn(
                name: "StepName",
                table: "ApprovalSteps");

            migrationBuilder.DropColumn(
                name: "TotalSteps",
                table: "ApprovalSteps");
        }
    }
}
