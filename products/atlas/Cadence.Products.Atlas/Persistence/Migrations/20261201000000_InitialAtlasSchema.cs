using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Atlas.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialAtlasSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "atlas");

        migrationBuilder.CreateTable(
            name: "audit_log_entries",
            schema: "atlas",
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
            name: "atlas_site_greenlight_records",
            schema: "atlas",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: false),
                CountryCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                RegulatoryApproved = table.Column<bool>(type: "boolean", nullable: false),
                ContractExecuted = table.Column<bool>(type: "boolean", nullable: false),
                EssentialDocumentsFiled = table.Column<bool>(type: "boolean", nullable: false),
                StaffDelegated = table.Column<bool>(type: "boolean", nullable: false),
                TrainingComplete = table.Column<bool>(type: "boolean", nullable: false),
                SupplyReady = table.Column<bool>(type: "boolean", nullable: false),
                CompletedFacetCount = table.Column<int>(type: "integer", nullable: false),
                IsGreenlit = table.Column<bool>(type: "boolean", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                EvaluatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_atlas_site_greenlight_records", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "atlas_doa_assignment_records",
            schema: "atlas",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: false),
                AssigneeActorId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Capability = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ScopeKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                EffectiveImmediately = table.Column<bool>(type: "boolean", nullable: false),
                PropagationLatencyMs = table.Column<double>(type: "double precision", nullable: false),
                SignatureReceiptId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_atlas_doa_assignment_records", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "atlas_monitoring_visit_records",
            schema: "atlas",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: false),
                VisitType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                MonitorActorId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ScheduledDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                FindingsJson = table.Column<string>(type: "text", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_atlas_monitoring_visit_records", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "atlas_essential_document_records",
            schema: "atlas",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: false),
                TmfZoneCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                FileName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ContentType = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                Sha256Digest = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                StorageKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                FiledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_atlas_essential_document_records", x => x.Id);
            });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("atlas", "audit_log_entries"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("atlas", "atlas_site_greenlight_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("atlas", "atlas_doa_assignment_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("atlas", "atlas_monitoring_visit_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("atlas", "atlas_essential_document_records"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("atlas", "atlas_essential_document_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("atlas", "atlas_monitoring_visit_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("atlas", "atlas_doa_assignment_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("atlas", "atlas_site_greenlight_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("atlas", "audit_log_entries"));

        migrationBuilder.DropTable(name: "atlas_essential_document_records", schema: "atlas");
        migrationBuilder.DropTable(name: "atlas_monitoring_visit_records", schema: "atlas");
        migrationBuilder.DropTable(name: "atlas_doa_assignment_records", schema: "atlas");
        migrationBuilder.DropTable(name: "atlas_site_greenlight_records", schema: "atlas");
        migrationBuilder.DropTable(name: "audit_log_entries", schema: "atlas");
    }
}
