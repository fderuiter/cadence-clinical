using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Products.Lens.Persistence.Migrations;

/// <summary>Creates immutable Lens workflow records and forced tenant policies.</summary>
public sealed partial class InitialLensSchema : Migration
{
    private const string Schema = LensDbContext.LensSchemaName;

    private static readonly string[] WorkflowTables =
        ["reference_ranges", "lab_import_jobs", "lab_flags", "imaging_reviews", "telemetry_evidence"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(Schema);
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
            constraints: table => table.PrimaryKey("PK_audit_log_entries", row => row.Id));
        migrationBuilder.CreateIndex(
            name: "IX_audit_log_entries_tenant_id",
            schema: Schema,
            table: "audit_log_entries",
            column: "tenant_id");
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, "audit_log_entries"));

        foreach (string name in WorkflowTables)
        {
            migrationBuilder.CreateTable(
                name: name,
                schema: Schema,
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    study_key = table.Column<Guid>(type: "uuid", nullable: false),
                    site_key = table.Column<Guid>(type: "uuid", nullable: true),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    ReasonForChange = table.Column<string>(type: "text", nullable: false),
                    VersionIndex = table.Column<long>(type: "bigint", nullable: false),
                },
                constraints: table => table.PrimaryKey($"PK_{name}", row => row.Id));
            migrationBuilder.CreateIndex(
                name: $"IX_{name}_tenant_id_study_key_site_key",
                schema: Schema,
                table: name,
                columns: ["tenant_id", "study_key", "site_key"]);
            migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, name));
        }

        migrationBuilder.AddColumn<bool>(
            name: "IsActive",
            schema: Schema,
            table: "reference_ranges",
            type: "boolean",
            nullable: false,
            defaultValue: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (string name in WorkflowTables)
        {
            migrationBuilder.DropTable(name, Schema);
        }

        migrationBuilder.DropTable("audit_log_entries", Schema);
    }
}
