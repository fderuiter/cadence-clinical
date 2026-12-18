using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Allocate.Persistence.Migrations;

/// <summary>
/// Creates the append-only <c>allocate_unblinding_attempts</c> restricted evidence table protected by
/// forced tenant RLS, <c>RESTRICTIVE</c> blinding RLS, and <c>23000</c> immutability trigger, and widens // deid-ignore
/// treatment arm columns on <c>allocate_treatment_arms</c> and <c>ip_kit_inventory_items</c> for AES-256-GCM ciphertext.
/// </summary>
public sealed partial class HardenAllocateBlindingAttemptsAndEncryptedArms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "ArmCode",
            schema: "allocate",
            table: "allocate_treatment_arms",
            type: "character varying(512)",
            maxLength: 512,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(128)",
            oldMaxLength: 128);

        migrationBuilder.AlterColumn<string>(
            name: "ArmLabel",
            schema: "allocate",
            table: "allocate_treatment_arms",
            type: "character varying(1024)",
            maxLength: 1024,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(256)",
            oldMaxLength: 256);

        migrationBuilder.AlterColumn<string>(
            name: "TreatmentArm",
            schema: "allocate",
            table: "ip_kit_inventory_items",
            type: "character varying(1024)",
            maxLength: 1024,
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
                allocation_id = table.Column<Guid>(type: "uuid", nullable: true),
                ActorId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Outcome = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FailureDetail = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                StepUpTokenHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AttemptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_allocate_unblinding_attempts", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_allocate_unblinding_attempts_tenant_id_study_key_AttemptedAtUtc",
            schema: "allocate",
            table: "allocate_unblinding_attempts",
            columns: new[] { "tenant_id", "study_key", "AttemptedAtUtc" });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("allocate", "allocate_unblinding_attempts"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableBlindingRoleBarrierSql());
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_unblinding_attempts"));
        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableImmutabilityTriggersSql());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_allocate_unblinding_attempts_immutable ON \"allocate\".\"allocate_unblinding_attempts\";");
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
            oldType: "character varying(1024)",
            oldMaxLength: 1024,
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "ArmLabel",
            schema: "allocate",
            table: "allocate_treatment_arms",
            type: "character varying(256)",
            maxLength: 256,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(1024)",
            oldMaxLength: 1024);

        migrationBuilder.AlterColumn<string>(
            name: "ArmCode",
            schema: "allocate",
            table: "allocate_treatment_arms",
            type: "character varying(128)",
            maxLength: 128,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(512)",
            oldMaxLength: 512);
    }
}
