using System;

using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Apps.Etmf.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class LeaseCompletenessOutbox : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "LeaseExpiresAt",
            table: "transactional_outbox",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NextAttemptAt",
            table: "transactional_outbox",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_transactional_outbox_pending_tenant_created",
            table: "transactional_outbox",
            columns: new[] { "tenant_id", "CreatedAt" },
            filter: "\"DispatchedAt\" IS NULL");

        // The attempt limit matches HttpEtmfCompletenessWebhookPublisher.MaxDeliveryAttempts when this shipped.
        migrationBuilder.Sql(
            StandaloneTenantIsolationSql.EnablePendingWorkDirectoryFunctionSql(
                "etmf",
                "transactional_outbox",
                "pending_completeness_tenant_ids",
                "t.\"EventType\" = 'etmf.completeness.webhook' AND t.\"DispatchedAt\" IS NULL AND t.\"Attempts\" < 12"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            StandaloneTenantIsolationSql.DisablePendingWorkDirectoryFunctionSql(
                "etmf",
                "transactional_outbox",
                "pending_completeness_tenant_ids",
                dropPolicy: true));

        migrationBuilder.DropIndex(
            name: "IX_transactional_outbox_pending_tenant_created",
            table: "transactional_outbox");

        migrationBuilder.DropColumn(
            name: "LeaseExpiresAt",
            table: "transactional_outbox");

        migrationBuilder.DropColumn(
            name: "NextAttemptAt",
            table: "transactional_outbox");
    }
}
