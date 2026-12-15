using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddOutboxW3cTraceContext : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "trace_parent",
            schema: "kernel",
            table: "outbox_quarantine_messages",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "trace_state",
            schema: "kernel",
            table: "outbox_quarantine_messages",
            type: "character varying(512)",
            maxLength: 512,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "trace_parent",
            schema: "kernel",
            table: "outbox_messages",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "trace_state",
            schema: "kernel",
            table: "outbox_messages",
            type: "character varying(512)",
            maxLength: 512,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "trace_parent",
            schema: "kernel",
            table: "outbox_quarantine_messages");

        migrationBuilder.DropColumn(
            name: "trace_state",
            schema: "kernel",
            table: "outbox_quarantine_messages");

        migrationBuilder.DropColumn(
            name: "trace_parent",
            schema: "kernel",
            table: "outbox_messages");

        migrationBuilder.DropColumn(
            name: "trace_state",
            schema: "kernel",
            table: "outbox_messages");
    }
}
