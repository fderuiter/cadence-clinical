using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Allocate.Persistence.Migrations;

/// <summary>
/// Consolidates emergency unblinding onto governed <c>randomization_allocations</c>, adds append-only
/// <c>allocate_unblinding_attempts</c> restricted evidence with forced RLS, RESTRICTIVE blinding role barrier,
/// and <c>23000</c> immutability trigger, and widens <c>ip_kit_inventory_items."TreatmentArm"</c> for AES-256-GCM ciphertext.
/// </summary>
public sealed partial class ConsolidateAllocateGovernanceAndUnblindingVault : Migration
{
    private const string Schema = AllocateDbContext.AllocateSchemaName;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_allocate_unblinding_events_allocate_randomization_allocations_allocation_id",
            schema: Schema,
            table: "allocate_unblinding_events");

        migrationBuilder.AddColumn<string>(
            name: "StudyCode",
            schema: Schema,
            table: "allocate_unblinding_events",
            type: "character varying(255)",
            maxLength: 255,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.AddColumn<string>(
            name: "SubjectCode",
            schema: Schema,
            table: "allocate_unblinding_events",
            type: "character varying(255)",
            maxLength: 255,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.AddColumn<string>(
            name: "PolicyVersion",
            schema: Schema,
            table: "allocate_unblinding_events",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValue: "v1");

        migrationBuilder.AddForeignKey(
            name: "FK_allocate_unblinding_events_randomization_allocations_allocation_id",
            schema: Schema,
            table: "allocate_unblinding_events",
            column: "allocation_id",
            principalSchema: Schema,
            principalTable: "randomization_allocations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AlterColumn<string>(
            name: "TreatmentArm",
            schema: Schema,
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
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                allocation_id = table.Column<Guid>(type: "uuid", nullable: true),
                SubjectCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                ActorId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Decision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FailureReason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                AttestationTokenHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ClinicalJustification = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                PolicyVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AttemptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_allocate_unblinding_attempts", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_allocate_unblinding_attempts_tenant_id_StudyCode_AttemptedAtUtc",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            columns: ["tenant_id", "StudyCode", "AttemptedAtUtc"]);

        migrationBuilder.CreateIndex(
            name: "IX_allocate_unblinding_attempts_tenant_id_AttestationTokenHash",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            columns: ["tenant_id", "AttestationTokenHash"]);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, "allocate_unblinding_attempts"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableBlindingRoleBarrierSql());
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_unblinding_attempts"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableImmutabilityTriggersSql());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("allocate_unblinding_attempts"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn(Schema, "allocate_unblinding_attempts"));
        migrationBuilder.DropTable(name: "allocate_unblinding_attempts", schema: Schema);

        migrationBuilder.AlterColumn<string>(
            name: "TreatmentArm",
            schema: Schema,
            table: "ip_kit_inventory_items",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(2048)",
            oldMaxLength: 2048,
            oldNullable: true);

        migrationBuilder.DropForeignKey(
            name: "FK_allocate_unblinding_events_randomization_allocations_allocation_id",
            schema: Schema,
            table: "allocate_unblinding_events");

        migrationBuilder.DropColumn(name: "PolicyVersion", schema: Schema, table: "allocate_unblinding_events");
        migrationBuilder.DropColumn(name: "SubjectCode", schema: Schema, table: "allocate_unblinding_events");
        migrationBuilder.DropColumn(name: "StudyCode", schema: Schema, table: "allocate_unblinding_events");

        migrationBuilder.AddForeignKey(
            name: "FK_allocate_unblinding_events_allocate_randomization_allocations_allocation_id",
            schema: Schema,
            table: "allocate_unblinding_events",
            column: "allocation_id",
            principalSchema: Schema,
            principalTable: "allocate_randomization_allocations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }
}
