using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddScopedIdempotencyRecordKey : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPrimaryKey(
            name: "PK_idempotency_records",
            schema: "kernel",
            table: "idempotency_records");

        migrationBuilder.AddColumn<Guid>(
            name: "sponsor_id",
            schema: "kernel",
            table: "idempotency_records",
            type: "uuid",
            nullable: false,
            defaultValue: Guid.Empty);

        migrationBuilder.AddColumn<Guid>(
            name: "study_id",
            schema: "kernel",
            table: "idempotency_records",
            type: "uuid",
            nullable: false,
            defaultValue: Guid.Empty);

        migrationBuilder.AddColumn<string>(
            name: "delegated_client_id",
            schema: "kernel",
            table: "idempotency_records",
            type: "character varying(256)",
            maxLength: 256,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<int>(
            name: "digest_version",
            schema: "kernel",
            table: "idempotency_records",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddPrimaryKey(
            name: "PK_idempotency_records",
            schema: "kernel",
            table: "idempotency_records",
            columns: new[] { "tenant_id", "sponsor_id", "study_id", "delegated_client_id", "command_type", "idempotency_key" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPrimaryKey(
            name: "PK_idempotency_records",
            schema: "kernel",
            table: "idempotency_records");

        migrationBuilder.DropColumn(
            name: "sponsor_id",
            schema: "kernel",
            table: "idempotency_records");

        migrationBuilder.DropColumn(
            name: "study_id",
            schema: "kernel",
            table: "idempotency_records");

        migrationBuilder.DropColumn(
            name: "delegated_client_id",
            schema: "kernel",
            table: "idempotency_records");

        migrationBuilder.DropColumn(
            name: "digest_version",
            schema: "kernel",
            table: "idempotency_records");

        migrationBuilder.AddPrimaryKey(
            name: "PK_idempotency_records",
            schema: "kernel",
            table: "idempotency_records",
            columns: new[] { "tenant_id", "idempotency_key" });
    }
}
