using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Allocate.Persistence.Migrations;

/// <summary>
/// Consolidates emergency unblinding onto governed <c>randomization_allocations</c>, evolves
/// <c>allocate_unblinding_attempts</c> to the governed vault schema while preserving forced RLS,
/// RESTRICTIVE blinding role barrier, and PostgreSQL insert-only immutability trigger, and widens
/// <c>ip_kit_inventory_items."TreatmentArm"</c> from 1024 to 2048 chars for AES-256-GCM ciphertext.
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
            oldType: "character varying(1024)",
            oldMaxLength: 1024,
            oldNullable: true);

        migrationBuilder.DropIndex(
            name: "IX_allocate_unblinding_attempts_tenant_id_study_key_AttemptedAtUtc",
            schema: Schema,
            table: "allocate_unblinding_attempts");

        migrationBuilder.DropColumn(name: "study_key", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "Outcome", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "FailureDetail", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "StepUpTokenHash", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "AuditBlockHash", schema: Schema, table: "allocate_unblinding_attempts");

        migrationBuilder.AddColumn<string>(
            name: "StudyCode",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(255)",
            maxLength: 255,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.AddColumn<string>(
            name: "SubjectCode",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Decision",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.AddColumn<string>(
            name: "FailureReason",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(512)",
            maxLength: 512,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AttestationTokenHash",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ClinicalJustification",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(1024)",
            maxLength: 1024,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PolicyVersion",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValue: "v1");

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
        migrationBuilder.DropIndex(
            name: "IX_allocate_unblinding_attempts_tenant_id_AttestationTokenHash",
            schema: Schema,
            table: "allocate_unblinding_attempts");

        migrationBuilder.DropIndex(
            name: "IX_allocate_unblinding_attempts_tenant_id_StudyCode_AttemptedAtUtc",
            schema: Schema,
            table: "allocate_unblinding_attempts");

        migrationBuilder.DropColumn(name: "PolicyVersion", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "ClinicalJustification", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "AttestationTokenHash", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "FailureReason", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "Decision", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "SubjectCode", schema: Schema, table: "allocate_unblinding_attempts");
        migrationBuilder.DropColumn(name: "StudyCode", schema: Schema, table: "allocate_unblinding_attempts");

        migrationBuilder.AddColumn<Guid>(
            name: "study_key",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "uuid",
            nullable: false,
            defaultValue: Guid.Empty);

        migrationBuilder.AddColumn<string>(
            name: "Outcome",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.AddColumn<string>(
            name: "FailureDetail",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(512)",
            maxLength: 512,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.AddColumn<string>(
            name: "StepUpTokenHash",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AuditBlockHash",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            type: "character varying(128)",
            maxLength: 128,
            nullable: false,
            defaultValue: string.Empty);

        migrationBuilder.CreateIndex(
            name: "IX_allocate_unblinding_attempts_tenant_id_study_key_AttemptedAtUtc",
            schema: Schema,
            table: "allocate_unblinding_attempts",
            columns: ["tenant_id", "study_key", "AttemptedAtUtc"]);

        migrationBuilder.AlterColumn<string>(
            name: "TreatmentArm",
            schema: Schema,
            table: "ip_kit_inventory_items",
            type: "character varying(1024)",
            maxLength: 1024,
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
