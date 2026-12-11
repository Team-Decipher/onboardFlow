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

            // Backfill immutable ApprovalWorkflowRuns and ApprovalWorkflowRunSteps for all existing ApprovalSteps
            // so in-progress reviews remain pinned to their pre-deployment workflow even if templates are edited later.
            migrationBuilder.Sql(@"
                -- 1a. Backfill workflow runs for existing steps that have a DocumentVersionId
                INSERT INTO ""ApprovalWorkflowRuns"" (
                    ""Id"",
                    ""CaseChecklistItemId"",
                    ""OnboardingCaseId"",
                    ""DocumentId"",
                    ""DocumentVersionId"",
                    ""DocumentVersionNumber"",
                    ""TotalSteps"",
                    ""CreatedAtUtc""
                )
                SELECT
                    gen_random_uuid(),
                    s.""CaseChecklistItemId"",
                    (ARRAY_AGG(s.""OnboardingCaseId"" ORDER BY s.""CreatedAtUtc""))[1],
                    (ARRAY_AGG(s.""DocumentId"" ORDER BY s.""CreatedAtUtc"") FILTER (WHERE s.""DocumentId"" IS NOT NULL))[1],
                    s.""DocumentVersionId"",
                    MAX(s.""DocumentVersionNumber""),
                    GREATEST(1, MAX(s.""TotalSteps""), COUNT(*)::int),
                    MIN(s.""CreatedAtUtc"")
                FROM ""ApprovalSteps"" s
                WHERE s.""ApprovalWorkflowRunId"" IS NULL
                  AND s.""DocumentVersionId"" IS NOT NULL
                  AND NOT EXISTS (
                      SELECT 1
                      FROM ""ApprovalWorkflowRuns"" r
                      WHERE r.""CaseChecklistItemId"" = s.""CaseChecklistItemId""
                        AND r.""DocumentVersionId"" = s.""DocumentVersionId""
                  )
                GROUP BY s.""CaseChecklistItemId"", s.""DocumentVersionId"";

                -- 1b. Backfill workflow runs for existing steps without a DocumentVersionId
                INSERT INTO ""ApprovalWorkflowRuns"" (
                    ""Id"",
                    ""CaseChecklistItemId"",
                    ""OnboardingCaseId"",
                    ""DocumentId"",
                    ""DocumentVersionId"",
                    ""DocumentVersionNumber"",
                    ""TotalSteps"",
                    ""CreatedAtUtc""
                )
                SELECT
                    gen_random_uuid(),
                    s.""CaseChecklistItemId"",
                    (ARRAY_AGG(s.""OnboardingCaseId"" ORDER BY s.""CreatedAtUtc""))[1],
                    (ARRAY_AGG(s.""DocumentId"" ORDER BY s.""CreatedAtUtc"") FILTER (WHERE s.""DocumentId"" IS NOT NULL))[1],
                    NULL,
                    s.""DocumentVersionNumber"",
                    GREATEST(1, MAX(s.""TotalSteps""), COUNT(*)::int),
                    MIN(s.""CreatedAtUtc"")
                FROM ""ApprovalSteps"" s
                WHERE s.""ApprovalWorkflowRunId"" IS NULL
                  AND s.""DocumentVersionId"" IS NULL
                  AND NOT EXISTS (
                      SELECT 1
                      FROM ""ApprovalWorkflowRuns"" r
                      WHERE r.""CaseChecklistItemId"" = s.""CaseChecklistItemId""
                        AND r.""DocumentVersionId"" IS NULL
                        AND r.""DocumentVersionNumber"" = s.""DocumentVersionNumber""
                  )
                GROUP BY s.""CaseChecklistItemId"", s.""DocumentVersionNumber"";

                -- 2. Link existing ApprovalSteps to their backfilled ApprovalWorkflowRun
                UPDATE ""ApprovalSteps"" s
                SET ""ApprovalWorkflowRunId"" = r.""Id""
                FROM ""ApprovalWorkflowRuns"" r
                WHERE s.""ApprovalWorkflowRunId"" IS NULL
                  AND r.""CaseChecklistItemId"" = s.""CaseChecklistItemId""
                  AND (
                      (s.""DocumentVersionId"" IS NOT NULL AND r.""DocumentVersionId"" = s.""DocumentVersionId"")
                      OR (s.""DocumentVersionId"" IS NULL AND r.""DocumentVersionId"" IS NULL AND r.""DocumentVersionNumber"" = s.""DocumentVersionNumber"")
                  );

                -- 3a. Snapshot configured ChecklistItemApprovalSteps (direct ChecklistItemId first, else ClientType default template by DocumentName)
                WITH resolved_template_item AS (
                    SELECT
                        r.""Id"" AS ""RunId"",
                        COALESCE(
                            CASE
                                WHEN EXISTS (
                                    SELECT 1
                                    FROM ""ChecklistItemApprovalSteps"" cs
                                    WHERE cs.""ChecklistItemId"" = oci.""ChecklistItemId""
                                ) THEN oci.""ChecklistItemId""
                                ELSE NULL
                            END,
                            (
                                SELECT ci.""Id""
                                FROM ""OnboardingCases"" oc
                                INNER JOIN ""ClientTypes"" ct ON ct.""Id"" = oc.""ClientTypeId""
                                INNER JOIN ""ChecklistItems"" ci ON ci.""ChecklistTemplateId"" = ct.""DefaultChecklistTemplateId""
                                WHERE oc.""Id"" = r.""OnboardingCaseId""
                                  AND ct.""DefaultChecklistTemplateId"" IS NOT NULL
                                  AND LOWER(BTRIM(ci.""DocumentName"")) = LOWER(BTRIM(oci.""DocumentName""))
                                  AND EXISTS (
                                      SELECT 1
                                      FROM ""ChecklistItemApprovalSteps"" cs
                                      WHERE cs.""ChecklistItemId"" = ci.""Id""
                                  )
                                ORDER BY ci.""OrderIndex""
                                LIMIT 1
                            )
                        ) AS ""TemplateChecklistItemId""
                    FROM ""ApprovalWorkflowRuns"" r
                    INNER JOIN ""OnboardingCaseItems"" oci ON oci.""Id"" = r.""CaseChecklistItemId""
                    WHERE NOT EXISTS (
                        SELECT 1
                        FROM ""ApprovalWorkflowRunSteps"" rs
                        WHERE rs.""ApprovalWorkflowRunId"" = r.""Id""
                    )
                )
                INSERT INTO ""ApprovalWorkflowRunSteps"" (
                    ""Id"",
                    ""ApprovalWorkflowRunId"",
                    ""SequenceOrder"",
                    ""StepName"",
                    ""ReviewerId"",
                    ""DueInDays""
                )
                SELECT
                    gen_random_uuid(),
                    rti.""RunId"",
                    cs.""SequenceOrder"",
                    cs.""StepName"",
                    cs.""ReviewerId"",
                    CASE WHEN cs.""DueInDays"" > 0 THEN cs.""DueInDays"" ELSE 2 END
                FROM resolved_template_item rti
                INNER JOIN ""ChecklistItemApprovalSteps"" cs ON cs.""ChecklistItemId"" = rti.""TemplateChecklistItemId""
                WHERE rti.""TemplateChecklistItemId"" IS NOT NULL
                ON CONFLICT (""ApprovalWorkflowRunId"", ""SequenceOrder"") DO NOTHING;

                -- 3b. Snapshot existing runtime ApprovalSteps for legacy/unconfigured runs (and any extra runtime stages)
                INSERT INTO ""ApprovalWorkflowRunSteps"" (
                    ""Id"",
                    ""ApprovalWorkflowRunId"",
                    ""SequenceOrder"",
                    ""StepName"",
                    ""ReviewerId"",
                    ""DueInDays""
                )
                SELECT DISTINCT ON (s.""ApprovalWorkflowRunId"", s.""SequenceOrder"")
                    gen_random_uuid(),
                    s.""ApprovalWorkflowRunId"",
                    CASE WHEN s.""SequenceOrder"" > 0 THEN s.""SequenceOrder"" ELSE 1 END,
                    COALESCE(s.""StepName"", ''),
                    s.""ReviewerId"",
                    0
                FROM ""ApprovalSteps"" s
                WHERE s.""ApprovalWorkflowRunId"" IS NOT NULL
                ORDER BY s.""ApprovalWorkflowRunId"", s.""SequenceOrder"", s.""CreatedAtUtc"" DESC
                ON CONFLICT (""ApprovalWorkflowRunId"", ""SequenceOrder"") DO NOTHING;

                -- 4. Keep ApprovalWorkflowRuns.TotalSteps aligned with the backfilled snapshot count
                UPDATE ""ApprovalWorkflowRuns"" r
                SET ""TotalSteps"" = GREATEST(1, sub.cnt)
                FROM (
                    SELECT ""ApprovalWorkflowRunId"", COUNT(*)::int AS cnt
                    FROM ""ApprovalWorkflowRunSteps""
                    GROUP BY ""ApprovalWorkflowRunId""
                ) sub
                WHERE r.""Id"" = sub.""ApprovalWorkflowRunId"";
            ");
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
