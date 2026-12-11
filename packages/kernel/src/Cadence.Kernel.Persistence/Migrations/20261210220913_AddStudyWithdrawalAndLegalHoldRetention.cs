using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddStudyWithdrawalAndLegalHoldRetention : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "legal_hold_active",
            schema: "kernel",
            table: "studies",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "retention_policy",
            schema: "kernel",
            table: "studies",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "retention_until",
            schema: "kernel",
            table: "studies",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "status",
            schema: "kernel",
            table: "studies",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "Active");

        migrationBuilder.AddColumn<Guid>(
            name: "withdrawal_attestation_id",
            schema: "kernel",
            table: "studies",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "withdrawal_reason",
            schema: "kernel",
            table: "studies",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "withdrawn_at",
            schema: "kernel",
            table: "studies",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_studies_tenant_id_withdrawal_attestation_id",
            schema: "kernel",
            table: "studies",
            columns: new[] { "tenant_id", "withdrawal_attestation_id" });

        migrationBuilder.AddForeignKey(
            name: "FK_studies_attestations_tenant_id_withdrawal_attestation_id",
            schema: "kernel",
            table: "studies",
            columns: new[] { "tenant_id", "withdrawal_attestation_id" },
            principalSchema: "kernel",
            principalTable: "attestations",
            principalColumns: new[] { "tenant_id", "id" },
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_studies_attestations_tenant_id_withdrawal_attestation_id",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropIndex(
            name: "IX_studies_tenant_id_withdrawal_attestation_id",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropColumn(
            name: "legal_hold_active",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropColumn(
            name: "retention_policy",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropColumn(
            name: "retention_until",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropColumn(
            name: "status",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropColumn(
            name: "withdrawal_attestation_id",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropColumn(
            name: "withdrawal_reason",
            schema: "kernel",
            table: "studies");

        migrationBuilder.DropColumn(
            name: "withdrawn_at",
            schema: "kernel",
            table: "studies");
    }
}
