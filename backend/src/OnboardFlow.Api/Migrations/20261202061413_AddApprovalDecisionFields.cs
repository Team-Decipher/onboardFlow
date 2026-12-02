using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnboardFlow.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddApprovalDecisionFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ApprovedByUserId",
                table: "ApprovalSteps",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalSteps_ApprovedByUserId",
                table: "ApprovalSteps",
                column: "ApprovedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_ApprovalSteps_Users_ApprovedByUserId",
                table: "ApprovalSteps",
                column: "ApprovedByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ApprovalSteps_Users_ApprovedByUserId",
                table: "ApprovalSteps");

            migrationBuilder.DropIndex(
                name: "IX_ApprovalSteps_ApprovedByUserId",
                table: "ApprovalSteps");

            migrationBuilder.DropColumn(
                name: "ApprovedByUserId",
                table: "ApprovalSteps");
        }
    }
}
