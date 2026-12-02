using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Blueprint.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialBlueprintSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "blueprint");

        migrationBuilder.CreateTable(
            name: "audit_log_entries",
            schema: "blueprint",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EntityName = table.Column<string>(type: "text", nullable: false),
                EntityId = table.Column<string>(type: "text", nullable: false),
                Action = table.Column<string>(type: "text", nullable: false),
                UserId = table.Column<string>(type: "text", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                OldValuesJson = table.Column<string>(type: "text", nullable: true),
                NewValuesJson = table.Column<string>(type: "text", nullable: true),
                PredecessorHash = table.Column<string>(type: "text", nullable: false),
                BlockHash = table.Column<string>(type: "text", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_audit_log_entries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "blueprint_protocol_builds",
            schema: "blueprint",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                ProtocolVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                BuildFingerprint = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ScheduleOfActivitiesCount = table.Column<int>(type: "integer", nullable: false),
                EditCheckCount = table.Column<int>(type: "integer", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CompiledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_blueprint_protocol_builds", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "blueprint_amendment_impacts",
            schema: "blueprint",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                BaselineVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TargetVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AffectedVisitsJson = table.Column<string>(type: "text", nullable: false),
                AffectedFormsJson = table.Column<string>(type: "text", nullable: false),
                AffectedEditChecksJson = table.Column<string>(type: "text", nullable: false),
                RegressedRuleIdsJson = table.Column<string>(type: "text", nullable: false),
                PreservesPriorEvidence = table.Column<bool>(type: "boolean", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                EvaluatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_blueprint_amendment_impacts", x => x.Id);
            });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("blueprint", "audit_log_entries"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("blueprint", "blueprint_protocol_builds"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("blueprint", "blueprint_amendment_impacts"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("blueprint", "blueprint_amendment_impacts"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("blueprint", "blueprint_protocol_builds"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("blueprint", "audit_log_entries"));

        migrationBuilder.DropTable(name: "blueprint_amendment_impacts", schema: "blueprint");
        migrationBuilder.DropTable(name: "blueprint_protocol_builds", schema: "blueprint");
        migrationBuilder.DropTable(name: "audit_log_entries", schema: "blueprint");
    }
}
