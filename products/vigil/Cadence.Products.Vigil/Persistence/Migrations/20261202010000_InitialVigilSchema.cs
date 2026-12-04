using System;

using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Products.Vigil.Persistence.Migrations;

/// <summary>Creates the Vigil schema, audit trail, and forced tenant RLS policies.</summary>
public sealed partial class InitialVigilSchema : Migration
{
    private const string Schema = VigilDbContext.VigilSchemaName;

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(Schema);

        migrationBuilder.CreateTable(
            name: "audit_log_entries",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EntityName = table.Column<string>(type: "text", nullable: false),
                EntityId = table.Column<string>(type: "text", nullable: false),
                Action = table.Column<string>(type: "text", nullable: false),
                UserId = table.Column<string>(type: "text", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                ChangesJson = table.Column<string>(type: "text", nullable: true),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
                PredecessorHash = table.Column<string>(type: "text", nullable: false),
                BlockHash = table.Column<string>(type: "text", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_audit_log_entries", row => row.Id);
            });

        migrationBuilder.CreateTable(
            name: "safety_cases",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyKey = table.Column<Guid>(type: "uuid", nullable: false),
                SiteKey = table.Column<Guid>(type: "uuid", nullable: false),
                ParticipantKey = table.Column<Guid>(type: "uuid", nullable: false),
                EventCode = table.Column<string>(type: "text", nullable: false),
                ReportedTerm = table.Column<string>(type: "text", nullable: false),
                OnsetDate = table.Column<DateOnly>(type: "date", nullable: false),
                IsSerious = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_safety_cases", row => row.Id);
            });

        migrationBuilder.CreateTable(
            name: "sae_reconciliations",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyKey = table.Column<Guid>(type: "uuid", nullable: false),
                SiteKey = table.Column<Guid>(type: "uuid", nullable: false),
                SafetyCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                FolioFormId = table.Column<Guid>(type: "uuid", nullable: false),
                FolioRevision = table.Column<long>(type: "bigint", nullable: false),
                FolioAuditBlockHash = table.Column<string>(type: "text", nullable: false),
                CaseRevision = table.Column<long>(type: "bigint", nullable: false),
                ComparisonVersion = table.Column<string>(type: "text", nullable: false),
                DiscrepanciesJson = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sae_reconciliations", row => row.Id);
                table.ForeignKey(
                    name: "FK_sae_reconciliations_safety_cases_SafetyCaseId",
                    column: row => row.SafetyCaseId,
                    principalSchema: Schema,
                    principalTable: "safety_cases",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "cec_dossiers",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyKey = table.Column<Guid>(type: "uuid", nullable: false),
                SiteKey = table.Column<Guid>(type: "uuid", nullable: false),
                DossierCode = table.Column<string>(type: "text", nullable: false),
                SafetyCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                MaskedSubjectCode = table.Column<string>(type: "text", nullable: false),
                ReportedTerm = table.Column<string>(type: "text", nullable: false),
                ReportedOnsetDate = table.Column<DateOnly>(type: "date", nullable: false),
                ReaderOneClassification = table.Column<string>(type: "text", nullable: false),
                ReaderTwoClassification = table.Column<string>(type: "text", nullable: false),
                DeterminationJson = table.Column<string>(type: "text", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cec_dossiers", row => row.Id);
                table.ForeignKey(
                    name: "FK_cec_dossiers_safety_cases_SafetyCaseId",
                    column: row => row.SafetyCaseId,
                    principalSchema: Schema,
                    principalTable: "safety_cases",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_audit_log_entries_tenant_id",
            schema: Schema,
            table: "audit_log_entries",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_safety_cases_tenant_id_StudyKey_SiteKey_EventCode",
            schema: Schema,
            table: "safety_cases",
            columns: new[] { "tenant_id", "StudyKey", "SiteKey", "EventCode" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_sae_reconciliations_SafetyCaseId",
            schema: Schema,
            table: "sae_reconciliations",
            column: "SafetyCaseId");

        migrationBuilder.CreateIndex(
            name: "IX_cec_dossiers_tenant_id_StudyKey_SiteKey_DossierCode",
            schema: Schema,
            table: "cec_dossiers",
            columns: new[] { "tenant_id", "StudyKey", "SiteKey", "DossierCode" },
            unique: true);

        migrationBuilder.CreateGxPProductSignatureTokens(Schema);
        migrationBuilder.CreateIndex("IX_cec_dossiers_SafetyCaseId", "cec_dossiers", "SafetyCaseId", Schema);
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, "audit_log_entries"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, "safety_cases"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, "sae_reconciliations"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, "cec_dossiers"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("consumed_signature_tokens", Schema);
        migrationBuilder.DropTable("cec_dossiers", Schema);
        migrationBuilder.DropTable("sae_reconciliations", Schema);
        migrationBuilder.DropTable("safety_cases", Schema);
        migrationBuilder.DropTable("audit_log_entries", Schema);
    }
}
