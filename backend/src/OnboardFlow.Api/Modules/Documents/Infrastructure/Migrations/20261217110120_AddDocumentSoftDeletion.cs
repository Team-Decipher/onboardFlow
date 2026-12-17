using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnboardFlow.Api.Modules.Documents.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentSoftDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_documents_case_id_checklist_item_id",
                schema: "documents",
                table: "documents");

            migrationBuilder.AddColumn<DateTime>(
                name: "deleted_at",
                schema: "documents",
                table: "documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "deleted_by_user_id",
                schema: "documents",
                table: "documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "deleted_reason",
                schema: "documents",
                table: "documents",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_deleted",
                schema: "documents",
                table: "documents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Users belongs to AppDbContext, outside the documents model.
            migrationBuilder.AddForeignKey(
                name: "FK_documents_Users_deleted_by_user_id", schema: "documents",
                table: "documents", column: "deleted_by_user_id",
                principalSchema: "public", principalTable: "Users", principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.CreateIndex(
                name: "IX_documents_case_id_checklist_item_id",
                schema: "documents",
                table: "documents",
                columns: new[] { "case_id", "checklist_item_id" },
                unique: true,
                filter: "NOT is_deleted");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_documents_Users_deleted_by_user_id", schema: "documents", table: "documents");

            migrationBuilder.DropIndex(
                name: "IX_documents_case_id_checklist_item_id",
                schema: "documents",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "deleted_at",
                schema: "documents",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "deleted_by_user_id",
                schema: "documents",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "deleted_reason",
                schema: "documents",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "is_deleted",
                schema: "documents",
                table: "documents");

            migrationBuilder.CreateIndex(
                name: "IX_documents_case_id_checklist_item_id",
                schema: "documents",
                table: "documents",
                columns: new[] { "case_id", "checklist_item_id" },
                unique: true);
        }
    }
}
