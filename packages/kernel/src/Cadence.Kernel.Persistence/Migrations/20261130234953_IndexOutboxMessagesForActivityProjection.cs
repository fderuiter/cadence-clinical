using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class IndexOutboxMessagesForActivityProjection : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_outbox_messages_tenant_id_enqueued_at_id",
            schema: "kernel",
            table: "outbox_messages",
            columns: new[] { "tenant_id", "enqueued_at", "id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_outbox_messages_tenant_id_enqueued_at_id",
            schema: "kernel",
            table: "outbox_messages");
    }
}
