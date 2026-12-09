using System;

using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddBc06EvidenceSignaturesAndNotifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "aggregate_version",
            schema: "kernel",
            table: "provenance_activities",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "delegated_client_id",
            schema: "kernel",
            table: "provenance_activities",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "occurred_valid",
            schema: "kernel",
            table: "provenance_activities",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "delegated_client_id",
            schema: "kernel",
            table: "audit_entries",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "hash_version",
            schema: "kernel",
            table: "audit_entries",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValue: "cadence.kernel.audit/v1");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "occurred_valid",
            schema: "kernel",
            table: "audit_entries",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "outcome",
            schema: "kernel",
            table: "audit_entries",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "Committed");

        migrationBuilder.AddColumn<long>(
            name: "target_version",
            schema: "kernel",
            table: "attestations",
            type: "bigint",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "clinical_notification_subscriptions",
            schema: "kernel",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                subscriber_actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                subscriber_actor_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                resource_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                event_type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                scope_ref = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                filter_expression = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                channel_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                endpoint = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                profile_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_status_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_clinical_notification_subscriptions", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "eligible_notification_deliveries",
            schema: "kernel",
            columns: table => new
            {
                delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                subscription_id = table.Column<Guid>(type: "uuid", nullable: false),
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                event_type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                subject_ref = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                aggregate_version = table.Column<long>(type: "bigint", nullable: false),
                channel_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                endpoint = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                eligible_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                deduplication_key = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_eligible_notification_deliveries", x => x.delivery_id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_audit_entries_tenant_id_recorded_at_sequence",
            schema: "kernel",
            table: "audit_entries",
            columns: new[] { "tenant_id", "recorded_at", "sequence" });

        migrationBuilder.CreateIndex(
            name: "IX_attestations_tenant_id_target_kind_target_id_target_version",
            schema: "kernel",
            table: "attestations",
            columns: new[] { "tenant_id", "target_kind", "target_id", "target_version" });

        migrationBuilder.CreateIndex(
            name: "IX_clinical_notification_subscriptions_tenant_id_status",
            schema: "kernel",
            table: "clinical_notification_subscriptions",
            columns: new[] { "tenant_id", "status" });

        migrationBuilder.CreateIndex(
            name: "IX_clinical_notification_subscriptions_tenant_id_subscriber_ac~",
            schema: "kernel",
            table: "clinical_notification_subscriptions",
            columns: new[] { "tenant_id", "subscriber_actor_id" });

        migrationBuilder.CreateIndex(
            name: "IX_eligible_notification_deliveries_tenant_id_deduplication_key",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            columns: new[] { "tenant_id", "deduplication_key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_eligible_notification_deliveries_tenant_id_subscription_id_~",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            columns: new[] { "tenant_id", "subscription_id", "eligible_at" });

        migrationBuilder.EnableTenantIsolation("kernel", "clinical_notification_subscriptions", "eligible_notification_deliveries");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DisableTenantIsolation("kernel", "clinical_notification_subscriptions", "eligible_notification_deliveries");

        migrationBuilder.DropTable(
            name: "clinical_notification_subscriptions",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "eligible_notification_deliveries",
            schema: "kernel");

        migrationBuilder.DropIndex(
            name: "IX_audit_entries_tenant_id_recorded_at_sequence",
            schema: "kernel",
            table: "audit_entries");

        migrationBuilder.DropIndex(
            name: "IX_attestations_tenant_id_target_kind_target_id_target_version",
            schema: "kernel",
            table: "attestations");

        migrationBuilder.DropColumn(
            name: "aggregate_version",
            schema: "kernel",
            table: "provenance_activities");

        migrationBuilder.DropColumn(
            name: "delegated_client_id",
            schema: "kernel",
            table: "provenance_activities");

        migrationBuilder.DropColumn(
            name: "occurred_valid",
            schema: "kernel",
            table: "provenance_activities");

        migrationBuilder.DropColumn(
            name: "delegated_client_id",
            schema: "kernel",
            table: "audit_entries");

        migrationBuilder.DropColumn(
            name: "hash_version",
            schema: "kernel",
            table: "audit_entries");

        migrationBuilder.DropColumn(
            name: "occurred_valid",
            schema: "kernel",
            table: "audit_entries");

        migrationBuilder.DropColumn(
            name: "outcome",
            schema: "kernel",
            table: "audit_entries");

        migrationBuilder.DropColumn(
            name: "target_version",
            schema: "kernel",
            table: "attestations");
    }
}
