using System;
using Cadence.Kernel.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAccountSecurityRecordsAndAuditModificationColumns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "work_queue_definitions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "work_queue_definitions",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "validation_runs",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "validation_runs",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "validation_findings",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "validation_findings",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "tenants",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "tenants",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "tenant_memberships",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "tenant_memberships",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "subscriptions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "subscriptions",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "study_standards_profiles",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "study_standards_profiles",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "study_sites",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "study_sites",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "studies",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "studies",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "standard_versions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "standard_versions",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "sites",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "sites",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "roles",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "roles",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "qualifications",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "qualifications",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "qualification_requirements",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "qualification_requirements",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "protocol_versions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "protocol_versions",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "proposals",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "proposals",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "people",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "people",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "patient_moved_links",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "patient_moved_links",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "participants",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "participants",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "organizations",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "organizations",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "observations",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "observations",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "library_items",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "library_items",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "identifier_types",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "identifier_types",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "grants",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "grants",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "form_version_snapshots",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "form_version_snapshots",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "enrollments",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "enrollments",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "effectivities",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "effectivities",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "concepts",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "concepts",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "concept_mappings",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "concept_mappings",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "collection_instances",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "collection_instances",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "code_systems",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "code_systems",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "code_system_versions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "code_system_versions",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "clinical_notification_subscriptions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "clinical_notification_subscriptions",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "attestations",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "attestations",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "assertions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "assertions",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "modified_at",
            schema: "kernel",
            table: "artifacts",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modified_by",
            schema: "kernel",
            table: "artifacts",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "account_security_records",
            schema: "kernel",
            columns: table => new
            {
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                stored_role = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                role_id = table.Column<Guid>(type: "uuid", nullable: true),
                username = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                is_locked = table.Column<bool>(type: "boolean", nullable: false),
                failed_attempt_count = table.Column<int>(type: "integer", nullable: false),
                locked_until_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                lockout_window_seconds = table.Column<int>(type: "integer", nullable: false),
                security_revision = table.Column<long>(type: "bigint", nullable: false),
                security_counter_value = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                last_unlocked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_unlocked_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_security_records", x => x.account_id);
                table.ForeignKey(
                    name: "FK_account_security_records_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_account_security_records_tenant_id_account_id",
            schema: "kernel",
            table: "account_security_records",
            columns: new[] { "tenant_id", "account_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_account_security_records_tenant_id_stored_role",
            schema: "kernel",
            table: "account_security_records",
            columns: new[] { "tenant_id", "stored_role" });

        migrationBuilder.EnableTenantIsolation("kernel", "account_security_records");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DisableTenantIsolation("kernel", "account_security_records");

        migrationBuilder.DropTable(
            name: "account_security_records",
            schema: "kernel");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "work_queue_definitions");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "work_queue_definitions");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "validation_runs");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "validation_runs");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "validation_findings");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "validation_findings");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "tenants");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "tenants");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "tenant_memberships");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "tenant_memberships");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "subscriptions");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "subscriptions");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "study_standards_profiles");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "study_standards_profiles");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "study_sites");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "study_sites");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "standard_versions");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "standard_versions");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "sites");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "sites");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "roles");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "roles");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "qualifications");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "qualifications");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "qualification_requirements");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "qualification_requirements");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "protocol_versions");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "protocol_versions");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "proposals");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "proposals");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "people");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "people");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "patient_moved_links");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "patient_moved_links");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "participants");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "participants");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "organizations");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "organizations");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "library_items");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "library_items");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "identifier_types");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "identifier_types");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "grants");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "grants");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "form_version_snapshots");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "form_version_snapshots");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "enrollments");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "enrollments");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "effectivities");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "effectivities");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "concepts");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "concepts");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "concept_mappings");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "concept_mappings");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "collection_instances");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "collection_instances");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "code_systems");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "code_systems");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "code_system_versions");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "code_system_versions");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "clinical_notification_subscriptions");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "clinical_notification_subscriptions");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "attestations");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "attestations");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "assertions");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "assertions");

        migrationBuilder.DropColumn(
            name: "modified_at",
            schema: "kernel",
            table: "artifacts");

        migrationBuilder.DropColumn(
            name: "modified_by",
            schema: "kernel",
            table: "artifacts");
    }
}
