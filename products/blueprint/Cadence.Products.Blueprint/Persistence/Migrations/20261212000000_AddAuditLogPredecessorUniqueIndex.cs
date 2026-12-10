using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Blueprint.Persistence.Migrations;

/// <summary>
/// Adds the fork-preventing unique composite index on <c>blueprint.audit_log_entries</c>
/// (<c>tenant_id</c>, <c>"EntityName"</c>, <c>"PredecessorHash"</c>).
/// </summary>
public sealed partial class AddAuditLogPredecessorUniqueIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "UX_audit_log_entries_tenant_entity_predecessor",
            schema: "blueprint",
            table: "audit_log_entries",
            columns: ["tenant_id", "EntityName", "PredecessorHash"],
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_audit_log_entries_tenant_entity_predecessor",
            schema: "blueprint",
            table: "audit_log_entries");
    }
}
