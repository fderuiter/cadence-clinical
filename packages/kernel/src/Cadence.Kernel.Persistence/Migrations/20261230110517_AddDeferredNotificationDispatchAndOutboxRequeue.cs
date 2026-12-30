using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddDeferredNotificationDispatchAndOutboxRequeue : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_outbox_quarantine_messages_tenant_id_outbox_message_id",
            schema: "kernel",
            table: "outbox_quarantine_messages");

        migrationBuilder.AddColumn<string>(
            name: "requeue_reason",
            schema: "kernel",
            table: "outbox_quarantine_messages",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "requeued_at",
            schema: "kernel",
            table: "outbox_quarantine_messages",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "requeued_by",
            schema: "kernel",
            table: "outbox_quarantine_messages",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "attempts",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "claimed_by",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "claimed_until",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "delivered_at",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "failed_at",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "last_error",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "max_attempts",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            type: "integer",
            nullable: false,
            defaultValue: 5);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "next_attempt_at",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "status",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "Pending");

        migrationBuilder.CreateIndex(
            name: "IX_outbox_quarantine_messages_tenant_id_outbox_message_id",
            schema: "kernel",
            table: "outbox_quarantine_messages",
            columns: new[] { "tenant_id", "outbox_message_id" },
            unique: true,
            filter: "requeued_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_eligible_notification_deliveries_tenant_id_status_next_atte~",
            schema: "kernel",
            table: "eligible_notification_deliveries",
            columns: new[] { "tenant_id", "status", "next_attempt_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_outbox_quarantine_messages_tenant_id_outbox_message_id",
            schema: "kernel",
            table: "outbox_quarantine_messages");

        migrationBuilder.DropIndex(
            name: "IX_eligible_notification_deliveries_tenant_id_status_next_atte~",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.DropColumn(
            name: "requeue_reason",
            schema: "kernel",
            table: "outbox_quarantine_messages");

        migrationBuilder.DropColumn(
            name: "requeued_at",
            schema: "kernel",
            table: "outbox_quarantine_messages");

        migrationBuilder.DropColumn(
            name: "requeued_by",
            schema: "kernel",
            table: "outbox_quarantine_messages");

        migrationBuilder.DropColumn(
            name: "attempts",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.DropColumn(
            name: "claimed_by",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.DropColumn(
            name: "claimed_until",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.DropColumn(
            name: "delivered_at",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.DropColumn(
            name: "failed_at",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.DropColumn(
            name: "last_error",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.DropColumn(
            name: "max_attempts",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.DropColumn(
            name: "next_attempt_at",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.DropColumn(
            name: "status",
            schema: "kernel",
            table: "eligible_notification_deliveries");

        migrationBuilder.CreateIndex(
            name: "IX_outbox_quarantine_messages_tenant_id_outbox_message_id",
            schema: "kernel",
            table: "outbox_quarantine_messages",
            columns: new[] { "tenant_id", "outbox_message_id" },
            unique: true);
    }
}
