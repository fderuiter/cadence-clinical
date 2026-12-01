using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class IndexOutboxMessagesForActivityProjection : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // If an earlier online index build was interrupted, PostgreSQL leaves an INVALID index entry behind
        // without recording this migration in __ef_migrations_history. Drop any leftover entry online first so
        // retrying MigrateAsync rebuilds a valid index without blocking clinical command appends.
        migrationBuilder.Sql(
            """DROP INDEX CONCURRENTLY IF EXISTS kernel."IX_outbox_messages_tenant_id_enqueued_at_id";""",
            suppressTransaction: true);

        migrationBuilder.CreateIndex(
            name: "IX_outbox_messages_tenant_id_enqueued_at_id",
            schema: "kernel",
            table: "outbox_messages",
            columns: new[] { "tenant_id", "enqueued_at", "id" })
            .Annotation("Npgsql:CreatedConcurrently", true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """DROP INDEX CONCURRENTLY IF EXISTS kernel."IX_outbox_messages_tenant_id_enqueued_at_id";""",
            suppressTransaction: true);
    }
}
