using System;

using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Core.GxP.Persistence.CoreAuditMigrations;

/// <summary>
/// Creates the Core-owned <c>core.audit_log_entries</c> table with forced tenant RLS and
/// fork-prevention unique index <c>UX_audit_log_entries_tenant_entity_predecessor</c>.
/// </summary>
public sealed partial class InitialCoreAuditSchema : Migration
{
    private const string Schema = CoreAuditDbContext.CoreSchemaName;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: Schema);

        migrationBuilder.CreateTable(
            name: "audit_log_entries",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EntityName = table.Column<string>(type: "text", nullable: false),
                EntityId = table.Column<string>(type: "text", nullable: false),
                Action = table.Column<string>(type: "text", nullable: false),
                UserId = table.Column<string>(type: "text", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                ChangesJson = table.Column<string>(type: "text", nullable: true),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
                PredecessorHash = table.Column<string>(type: "text", nullable: false),
                BlockHash = table.Column<string>(type: "text", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_audit_log_entries", row => row.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_audit_log_entries_tenant_id",
            schema: Schema,
            table: "audit_log_entries",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "UX_audit_log_entries_tenant_entity_predecessor",
            schema: Schema,
            table: "audit_log_entries",
            columns: ["tenant_id", "EntityName", "PredecessorHash"],
            unique: true);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, "audit_log_entries"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn(Schema, "audit_log_entries"));
        migrationBuilder.DropTable(name: "audit_log_entries", schema: Schema);
    }
}
