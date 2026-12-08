using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

using NpgsqlTypes;

#nullable disable

namespace Cadence.Products.Atlas.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAtlasComplianceSlice : Migration
{
    private static readonly string[] ComplianceCacheColumns = ["tenant_id", "StudyCode", "SiteCode", "Milestone"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "atlas");

        migrationBuilder.Sql(
            """
            ALTER TABLE atlas.audit_log_entries
                ADD COLUMN IF NOT EXISTS "ChangesJson" text NULL,
                ADD COLUMN IF NOT EXISTS "VersionIndex" bigint NOT NULL DEFAULT 1;
            CREATE INDEX IF NOT EXISTS "IX_audit_log_entries_tenant_id"
                ON atlas.audit_log_entries (tenant_id);
            """);

        migrationBuilder.CreateTable(
            name: "site_compliance_caches",
            schema: "atlas",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Milestone = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                IsComplete = table.Column<bool>(type: "boolean", nullable: false),
                IsActivated = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                ActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ActivatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                Version = table.Column<int>(type: "integer", nullable: false),
                missing_documents = table.Column<string[]>(type: "text[]", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_site_compliance_caches", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "site_activation_periods",
            schema: "atlas",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                SiteComplianceCacheId = table.Column<Guid>(type: "uuid", nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Milestone = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                IsComplete = table.Column<bool>(type: "boolean", nullable: false),
                missing_documents = table.Column<string[]>(type: "text[]", nullable: false),
                IsActivated = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                ActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ActivatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                valid_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                recorded_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_site_activation_periods", x => x.Id);
                table.ForeignKey(
                    name: "FK_site_activation_periods_site_compliance_caches_SiteComplian~",
                    column: x => x.SiteComplianceCacheId,
                    principalSchema: "atlas",
                    principalTable: "site_compliance_caches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_site_compliance_caches_tenant_id_StudyCode_SiteCode_Milesto~",
            schema: "atlas",
            table: "site_compliance_caches",
            columns: ComplianceCacheColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_site_activation_periods_SiteComplianceCacheId",
            schema: "atlas",
            table: "site_activation_periods",
            column: "SiteComplianceCacheId");

        migrationBuilder.CreateIndex(
            name: "IX_site_activation_periods_tenant_id_StudyCode_SiteCode_Milest~",
            schema: "atlas",
            table: "site_activation_periods",
            columns: ComplianceCacheColumns);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("atlas", "site_compliance_caches"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("atlas", "site_activation_periods"));
        migrationBuilder.EnableBitemporalGuards("atlas", "site_activation_periods", "SiteComplianceCacheId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DisableBitemporalGuards("atlas", "site_activation_periods");
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("atlas", "site_activation_periods"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("atlas", "site_compliance_caches"));

        migrationBuilder.DropTable(name: "site_activation_periods", schema: "atlas");
        migrationBuilder.DropTable(name: "site_compliance_caches", schema: "atlas");
    }
}
