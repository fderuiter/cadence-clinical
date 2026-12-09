using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Allocate.Persistence.Migrations;

/// <summary>
/// Adds append-only <c>allocate_unblinding_attempts</c> restricted evidence storage, extends
/// <c>allocate_unblinding_events</c> for the unified governed allocation store, expands
/// <c>ip_kit_inventory_items.TreatmentArm</c> for AES-256-GCM ciphertext, and enforces
/// <c>cadence_allocate_role</c> isolation, <c>RESTRICTIVE</c> blinding RLS, and <c>23000</c>
/// insert-only triggers across all blinding and unblinding evidence tables.
/// </summary>
public sealed partial class ConsolidateAllocateUnblindingVaultAndEncryptedKits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_allocate_unblinding_events_allocate_randomization_allocations_allocation_id",
            schema: "allocate",
            table: "allocate_unblinding_events");

        migrationBuilder.AddColumn<string>(
            name: "SubjectCode",
            schema: "allocate",
            table: "allocate_unblinding_events",
            type: "character varying(255)",
            maxLength: 255,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.AddColumn<string>(
            name: "PolicyVersion",
            schema: "allocate",
            table: "allocate_unblinding_events",
            type: "character varying(128)",
            maxLength: 128,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.AddColumn<string>(
            name: "ApprovalsSummary",
            schema: "allocate",
            table: "allocate_unblinding_events",
            type: "character varying(512)",
            maxLength: 512,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.AlterColumn<string>(
            name: "TreatmentArm",
            schema: "allocate",
            table: "ip_kit_inventory_items",
            type: "character varying(2048)",
            maxLength: 2048,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(255)",
            oldMaxLength: 255,
            oldNullable: true);

        migrationBuilder.CreateTable(
            name: "allocate_unblinding_attempts",
            schema: "allocate",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                allocation_id = table.Column<Guid>(type: "uuid", nullable: false),
                ActorId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Outcome = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FailureCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AttestationTokenHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ClinicalJustification = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                PolicyVersion = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AttemptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_allocate_unblinding_attempts", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_allocate_unblinding_attempts_tenant_id_allocation_id_AttemptedAtUtc",
            schema: "allocate",
            table: "allocate_unblinding_attempts",
            columns: new[] { "tenant_id", "allocation_id", "AttemptedAtUtc" });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("allocate", "allocate_unblinding_attempts"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableBlindingRoleBarrierSql());
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_unblinding_attempts"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("randomization_schemes"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("randomization_list_slots"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("randomization_allocations"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("ip_kit_inventory_items"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableImmutabilityTriggersSql());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("ip_kit_inventory_items"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("randomization_allocations"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("randomization_list_slots"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("randomization_schemes"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("allocate_unblinding_attempts"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("allocate", "allocate_unblinding_attempts"));
        migrationBuilder.DropTable(name: "allocate_unblinding_attempts", schema: "allocate");

        migrationBuilder.AlterColumn<string>(
            name: "TreatmentArm",
            schema: "allocate",
            table: "ip_kit_inventory_items",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(2048)",
            oldMaxLength: 2048,
            oldNullable: true);

        migrationBuilder.DropColumn(name: "ApprovalsSummary", schema: "allocate", table: "allocate_unblinding_events");
        migrationBuilder.DropColumn(name: "PolicyVersion", schema: "allocate", table: "allocate_unblinding_events");
        migrationBuilder.DropColumn(name: "SubjectCode", schema: "allocate", table: "allocate_unblinding_events");

        migrationBuilder.AddForeignKey(
            name: "FK_allocate_unblinding_events_allocate_randomization_allocations_allocation_id",
            schema: "allocate",
            table: "allocate_unblinding_events",
            column: "allocation_id",
            principalSchema: "allocate",
            principalTable: "allocate_randomization_allocations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }
}
