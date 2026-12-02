using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Assure.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialAssureSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "assure");

        migrationBuilder.CreateTable(
            name: "audit_log_entries",
            schema: "assure",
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
            name: "assure_ctq_factors",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                FactorCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                RiskLevel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ToleranceLimit = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                RegisteredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assure_ctq_factors", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "assure_capa_records",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                ctq_factor_id = table.Column<Guid>(type: "uuid", nullable: false),
                CapaCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Severity = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Summary = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                OpenedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ClosedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assure_capa_records", x => x.Id);
                table.ForeignKey(
                    name: "FK_assure_capa_records_assure_ctq_factors_ctq_factor_id",
                    column: x => x.ctq_factor_id,
                    principalSchema: "assure",
                    principalTable: "assure_ctq_factors",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "assure_lock_readiness_snapshots",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                ReadinessScorePercent = table.Column<int>(type: "integer", nullable: false),
                IsLockReady = table.Column<bool>(type: "boolean", nullable: false),
                BlockersJson = table.Column<string>(type: "text", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                EvaluatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assure_lock_readiness_snapshots", x => x.Id);
            });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "audit_log_entries"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "assure_ctq_factors"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "assure_capa_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "assure_lock_readiness_snapshots"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "assure_lock_readiness_snapshots"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "assure_capa_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "assure_ctq_factors"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "audit_log_entries"));

        migrationBuilder.DropTable(name: "assure_lock_readiness_snapshots", schema: "assure");
        migrationBuilder.DropTable(name: "assure_capa_records", schema: "assure");
        migrationBuilder.DropTable(name: "assure_ctq_factors", schema: "assure");
        migrationBuilder.DropTable(name: "audit_log_entries", schema: "assure");
    }
}
