using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Folio.Persistence.Migrations;

/// <inheritdoc />
public partial class AddFolioCodingSynonymsSlice : Migration
{
    private static readonly string[] TenantScopeStudyStatus = ["tenant_id", "Scope", "StudyKey", "Status"];
    private static readonly string[] TenantStudyCreatedAt = ["tenant_id", "StudyKey", "CreatedAt"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "folio");

        migrationBuilder.Sql(
            """
            ALTER TABLE folio.audit_log_entries
                ADD COLUMN IF NOT EXISTS "ChangesJson" text NULL,
                ADD COLUMN IF NOT EXISTS "VersionIndex" bigint NOT NULL DEFAULT 1;
            CREATE INDEX IF NOT EXISTS "IX_audit_log_entries_tenant_id"
                ON folio.audit_log_entries (tenant_id);
            """);

        migrationBuilder.CreateTable(
            name: "bulk_synonym_import_jobs",
            schema: "folio",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                Scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                StudyKey = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                FileHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                TotalRows = table.Column<int>(type: "integer", nullable: false),
                ValidRows = table.Column<int>(type: "integer", nullable: false),
                DuplicateRows = table.Column<int>(type: "integer", nullable: false),
                InvalidRows = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_bulk_synonym_import_jobs", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "synonym_rules",
            schema: "folio",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                Scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                StudyKey = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                VerbatimText = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                DictionaryType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                DictionaryVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TargetCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                TargetTerm = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                TargetLevel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ImportJobId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_synonym_rules", x => x.Id);
                table.ForeignKey(
                    name: "FK_synonym_rules_bulk_synonym_import_jobs_ImportJobId",
                    column: x => x.ImportJobId,
                    principalSchema: "folio",
                    principalTable: "bulk_synonym_import_jobs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_bulk_synonym_import_jobs_tenant_id_StudyKey_CreatedAt",
            schema: "folio",
            table: "bulk_synonym_import_jobs",
            columns: TenantStudyCreatedAt);

        migrationBuilder.CreateIndex(
            name: "IX_synonym_rules_ImportJobId",
            schema: "folio",
            table: "synonym_rules",
            column: "ImportJobId");

        migrationBuilder.CreateIndex(
            name: "IX_synonym_rules_tenant_id_Scope_StudyKey_Status",
            schema: "folio",
            table: "synonym_rules",
            columns: TenantScopeStudyStatus);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("folio", "bulk_synonym_import_jobs"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("folio", "synonym_rules"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("folio", "synonym_rules"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("folio", "bulk_synonym_import_jobs"));

        migrationBuilder.DropTable(name: "synonym_rules", schema: "folio");
        migrationBuilder.DropTable(name: "bulk_synonym_import_jobs", schema: "folio");
    }
}
