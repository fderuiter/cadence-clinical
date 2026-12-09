using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Allocate.Persistence.Migrations;

/// <summary>
/// Adds AES-256-GCM <c>ArmCiphertext</c> storage on randomization allocations, durable opaque
/// <c>allocate_unblinding_notifications</c>, and idempotent blinding role-barrier enforcement
/// revoking <c>cadence_blueprint_role</c>, <c>cadence_vigil_role</c>, and <c>cadence_lens_role</c>.
/// </summary>
public sealed partial class AddEncryptedAllocationsUnblindingNotificationsAndRoleBarrier : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ArmCiphertext",
            schema: "allocate",
            table: "allocate_randomization_allocations",
            type: "character varying(2048)",
            maxLength: 2048,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.CreateTable(
            name: "allocate_unblinding_notifications",
            schema: "allocate",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                unblinding_event_id = table.Column<Guid>(type: "uuid", nullable: false),
                OpaqueReference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                AttemptCount = table.Column<int>(type: "integer", nullable: false),
                last_delivery_attempt_id = table.Column<Guid>(type: "uuid", nullable: true),
                CommittedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DueByUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DispatchedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                FailedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_allocate_unblinding_notifications", x => x.Id);
                table.ForeignKey(
                    name: "FK_allocate_unblinding_notifications_allocate_unblinding_events_unblinding_event_id",
                    column: x => x.unblinding_event_id,
                    principalSchema: "allocate",
                    principalTable: "allocate_unblinding_events",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_allocate_unblinding_notifications_unblinding_event_id",
            schema: "allocate",
            table: "allocate_unblinding_notifications",
            column: "unblinding_event_id");

        migrationBuilder.CreateIndex(
            name: "IX_allocate_unblinding_notifications_tenant_id_unblinding_event_id",
            schema: "allocate",
            table: "allocate_unblinding_notifications",
            columns: new[] { "tenant_id", "unblinding_event_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_allocate_unblinding_notifications_tenant_id_Status_DueByUtc",
            schema: "allocate",
            table: "allocate_unblinding_notifications",
            columns: new[] { "tenant_id", "Status", "DueByUtc" });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("allocate", "allocate_unblinding_notifications"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableBlindingRoleBarrierSql());
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_unblinding_notifications"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableImmutabilityTriggersSql());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("allocate_unblinding_notifications"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("allocate", "allocate_unblinding_notifications"));
        migrationBuilder.DropTable(name: "allocate_unblinding_notifications", schema: "allocate");
        migrationBuilder.DropColumn(
            name: "ArmCiphertext",
            schema: "allocate",
            table: "allocate_randomization_allocations");
    }
}
