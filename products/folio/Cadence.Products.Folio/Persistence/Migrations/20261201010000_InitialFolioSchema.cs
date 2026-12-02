using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Folio.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialFolioSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "folio");

        migrationBuilder.CreateTable(
            name: "audit_log_entries",
            schema: "folio",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EntityName = table.Column<string>(type: "text", nullable: false),
                EntityId = table.Column<string>(type: "text", nullable: false),
                Action = table.Column<string>(type: "text", nullable: false),
                UserId = table.Column<string>(type: "text", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                OldValuesJson = table.Column<string>(type: "text", nullable: true),
                NewValuesJson = table.Column<string>(type: "text", nullable: true),
                PredecessorHash = table.Column<string>(type: "text", nullable: false),
                BlockHash = table.Column<string>(type: "text", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_audit_log_entries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "folio_form_records",
            schema: "folio",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                VisitCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FormCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ObservationsJson = table.Column<string>(type: "text", nullable: false),
                SignatureReceiptId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_folio_form_records", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "folio_edit_check_results",
            schema: "folio",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                form_id = table.Column<Guid>(type: "uuid", nullable: false),
                RuleCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                FieldCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Passed = table.Column<bool>(type: "boolean", nullable: false),
                Severity = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Message = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                EvaluatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_folio_edit_check_results", x => x.Id);
                table.ForeignKey(
                    name: "FK_folio_edit_check_results_folio_form_records_form_id",
                    column: x => x.form_id,
                    principalSchema: "folio",
                    principalTable: "folio_form_records",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "folio_query_records",
            schema: "folio",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                form_id = table.Column<Guid>(type: "uuid", nullable: false),
                FieldCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                QuestionText = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                ResponseText = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                ResolutionNote = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_folio_query_records", x => x.Id);
                table.ForeignKey(
                    name: "FK_folio_query_records_folio_form_records_form_id",
                    column: x => x.form_id,
                    principalSchema: "folio",
                    principalTable: "folio_form_records",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "folio_sdv_verifications",
            schema: "folio",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                form_id = table.Column<Guid>(type: "uuid", nullable: false),
                FormVersionIndex = table.Column<long>(type: "bigint", nullable: false),
                SourceReference = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                VerificationOutcome = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                VerifiedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                VerifiedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_folio_sdv_verifications", x => x.Id);
                table.ForeignKey(
                    name: "FK_folio_sdv_verifications_folio_form_records_form_id",
                    column: x => x.form_id,
                    principalSchema: "folio",
                    principalTable: "folio_form_records",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "folio_esource_attestations",
            schema: "folio",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                form_id = table.Column<Guid>(type: "uuid", nullable: false),
                SourceSystem = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ExternalRecordId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                PayloadSha256 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SignatureReceiptId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AttestedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_folio_esource_attestations", x => x.Id);
                table.ForeignKey(
                    name: "FK_folio_esource_attestations_folio_form_records_form_id",
                    column: x => x.form_id,
                    principalSchema: "folio",
                    principalTable: "folio_form_records",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("folio", "audit_log_entries"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("folio", "folio_form_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("folio", "folio_edit_check_results"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("folio", "folio_query_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("folio", "folio_sdv_verifications"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("folio", "folio_esource_attestations"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("folio", "folio_esource_attestations"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("folio", "folio_sdv_verifications"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("folio", "folio_query_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("folio", "folio_edit_check_results"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("folio", "folio_form_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("folio", "audit_log_entries"));

        migrationBuilder.DropTable(name: "folio_esource_attestations", schema: "folio");
        migrationBuilder.DropTable(name: "folio_sdv_verifications", schema: "folio");
        migrationBuilder.DropTable(name: "folio_query_records", schema: "folio");
        migrationBuilder.DropTable(name: "folio_edit_check_results", schema: "folio");
        migrationBuilder.DropTable(name: "folio_form_records", schema: "folio");
        migrationBuilder.DropTable(name: "audit_log_entries", schema: "folio");
    }
}
