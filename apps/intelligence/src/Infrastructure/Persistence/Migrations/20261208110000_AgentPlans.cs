using System;

using Cadence.Kernel.Modules;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Modules.Intelligence.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AgentPlans : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "agent_plans",
            schema: "intelligence",
            columns: table => new
            {
                artifact_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_id = table.Column<Guid>(type: "uuid", nullable: false),
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                content = table.Column<byte[]>(type: "bytea", nullable: false),
                size_bytes = table.Column<long>(type: "bigint", nullable: false),
                content_hash = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                media_type = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                stored_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_agent_plans", x => x.artifact_version_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_agent_plans_run",
            schema: "intelligence",
            table: "agent_plans",
            columns: new[] { "tenant_id", "run_id" });

        migrationBuilder.CreateIndex(
            name: "ix_agent_plans_study",
            schema: "intelligence",
            table: "agent_plans",
            columns: new[] { "tenant_id", "study_id", "stored_at" });

        // Tenant isolation (K-ID-2): forced Row-Level Security keyed on tenant_id, as on the module's other tables.
        migrationBuilder.Sql(ModuleTenantIsolationSql.EnableForTenantColumn(IntelligenceDbContext.Schema, AgentPlanConfiguration.Table));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "agent_plans",
            schema: "intelligence");
    }
}
