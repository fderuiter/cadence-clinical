using System;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddKernelRuntimeGovernanceTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "configuration_revisions",
            schema: "kernel",
            columns: table => new
            {
                record_id = table.Column<Guid>(type: "uuid", nullable: false),
                sequence = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                revision_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                environment_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                schema_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                content_sha256 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                previous_record_id = table.Column<Guid>(type: "uuid", nullable: true),
                previous_revision_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_configuration_revisions", x => x.record_id);
            });

        migrationBuilder.CreateTable(
            name: "operational_incidents",
            schema: "kernel",
            columns: table => new
            {
                incident_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                affected_family = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                severity = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                category = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                scope_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                occurred_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                resolved_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_operational_incidents", x => x.incident_id);
            });

        migrationBuilder.CreateTable(
            name: "operation_family_latch_events",
            schema: "kernel",
            columns: table => new
            {
                sequence = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                family = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                requires_requalification = table.Column<bool>(type: "boolean", nullable: false),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                source_host = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_operation_family_latch_events", x => x.sequence);
            });

        migrationBuilder.CreateTable(
            name: "release_promotions",
            schema: "kernel",
            columns: table => new
            {
                promotion_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                release_tag = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                image_digest_sha256 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                config_revision_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                config_revision_sha256 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                target_environment = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                min_compatible_reader_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                max_writer_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                accepted_state_format = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                qualification_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_release_promotions", x => x.promotion_id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_configuration_revisions_tenant_id_environment_name_sequence",
            schema: "kernel",
            table: "configuration_revisions",
            columns: new[] { "tenant_id", "environment_name", "sequence" });

        migrationBuilder.CreateIndex(
            name: "IX_configuration_revisions_tenant_id_environment_name_status_s~",
            schema: "kernel",
            table: "configuration_revisions",
            columns: new[] { "tenant_id", "environment_name", "status", "sequence" });

        migrationBuilder.CreateIndex(
            name: "UX_configuration_revisions_activated_predecessor",
            schema: "kernel",
            table: "configuration_revisions",
            columns: new[] { "tenant_id", "environment_name", "previous_record_id" },
            unique: true,
            filter: "status = 'Activated' AND previous_record_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "UX_configuration_revisions_activated_root",
            schema: "kernel",
            table: "configuration_revisions",
            columns: new[] { "tenant_id", "environment_name" },
            unique: true,
            filter: "status = 'Activated' AND previous_record_id IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_operational_incidents_tenant_id_affected_family_occurred_at~",
            schema: "kernel",
            table: "operational_incidents",
            columns: new[] { "tenant_id", "affected_family", "occurred_at_utc" });

        migrationBuilder.CreateIndex(
            name: "IX_operational_incidents_tenant_id_occurred_at_utc",
            schema: "kernel",
            table: "operational_incidents",
            columns: new[] { "tenant_id", "occurred_at_utc" });

        migrationBuilder.CreateIndex(
            name: "IX_operational_incidents_tenant_id_scope_key_occurred_at_utc",
            schema: "kernel",
            table: "operational_incidents",
            columns: new[] { "tenant_id", "scope_key", "occurred_at_utc" });

        migrationBuilder.CreateIndex(
            name: "IX_operation_family_latch_events_family_sequence",
            schema: "kernel",
            table: "operation_family_latch_events",
            columns: new[] { "family", "sequence" });

        migrationBuilder.CreateIndex(
            name: "IX_release_promotions_tenant_id_target_environment_recorded_at~",
            schema: "kernel",
            table: "release_promotions",
            columns: new[] { "tenant_id", "target_environment", "recorded_at_utc" });

        migrationBuilder.CreateIndex(
            name: "IX_release_promotions_tenant_id_target_environment_status_reco~",
            schema: "kernel",
            table: "release_promotions",
            columns: new[] { "tenant_id", "target_environment", "status", "recorded_at_utc" });

        migrationBuilder.EnableTenantIsolation(
            "kernel",
            "configuration_revisions",
            "release_promotions",
            "operational_incidents");
        migrationBuilder.Sql(
            """
            ALTER TABLE "kernel"."operation_family_latch_events" ENABLE ROW LEVEL SECURITY;
            ALTER TABLE "kernel"."operation_family_latch_events" FORCE ROW LEVEL SECURITY;
            CREATE POLICY "operation_family_latch_control" ON "kernel"."operation_family_latch_events"
                USING (true)
                WITH CHECK (true);
            """);
        migrationBuilder.CreateInsertOnlyGuards(
            "kernel",
            "configuration_revisions",
            "release_promotions",
            "operational_incidents",
            "operation_family_latch_events");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropInsertOnlyGuards(
            "kernel",
            "configuration_revisions",
            "release_promotions",
            "operational_incidents",
            "operation_family_latch_events");
        migrationBuilder.Sql(
            """
            DROP POLICY IF EXISTS "operation_family_latch_control" ON "kernel"."operation_family_latch_events";
            ALTER TABLE "kernel"."operation_family_latch_events" NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE "kernel"."operation_family_latch_events" DISABLE ROW LEVEL SECURITY;
            """);
        migrationBuilder.DisableTenantIsolation(
            "kernel",
            "configuration_revisions",
            "release_promotions",
            "operational_incidents");

        migrationBuilder.DropTable(
            name: "configuration_revisions",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "operational_incidents",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "operation_family_latch_events",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "release_promotions",
            schema: "kernel");
    }
}
