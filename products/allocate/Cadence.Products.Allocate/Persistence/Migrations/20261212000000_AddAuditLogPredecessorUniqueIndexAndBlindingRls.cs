using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Allocate.Persistence.Migrations;

/// <summary>
/// Adds the fork-preventing unique composite index on <c>allocate.audit_log_entries</c>
/// (<c>tenant_id</c>, <c>"EntityName"</c>, <c>"PredecessorHash"</c>) and attaches the
/// <c>RESTRICTIVE</c> blinding RLS policy (<c>cadence_allocate_role</c> + <c>cadence.blinding_scope = 'allocate'</c>).
/// </summary>
public sealed partial class AddAuditLogPredecessorUniqueIndexAndBlindingRls : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "UX_audit_log_entries_tenant_entity_predecessor",
            schema: "allocate",
            table: "audit_log_entries",
            columns: ["tenant_id", "EntityName", "PredecessorHash"],
            unique: true);

        migrationBuilder.Sql(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("audit_log_entries"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(AllocateBlindingIsolationSql.DisableRestrictiveBlindingRlsPolicy("audit_log_entries"));

        migrationBuilder.DropIndex(
            name: "UX_audit_log_entries_tenant_entity_predecessor",
            schema: "allocate",
            table: "audit_log_entries");
    }
}
