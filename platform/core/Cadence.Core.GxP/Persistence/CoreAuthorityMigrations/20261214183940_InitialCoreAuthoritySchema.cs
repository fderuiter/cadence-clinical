using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Core.GxP.Persistence.CoreAuthorityMigrations;

/// <inheritdoc />
public partial class InitialCoreAuthoritySchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "core");

        migrationBuilder.CreateTable(
            name: "authority_audit_log_entries",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EntityName = table.Column<string>(type: "text", nullable: false),
                EntityId = table.Column<string>(type: "text", nullable: false),
                Action = table.Column<string>(type: "text", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UserId = table.Column<string>(type: "text", nullable: false),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
                ChangesJson = table.Column<string>(type: "text", nullable: true),
                PredecessorHash = table.Column<string>(type: "text", nullable: false),
                BlockHash = table.Column<string>(type: "text", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_authority_audit_log_entries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "authority_grants",
            schema: "core",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                capability = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                scope_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_authority_grants", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "enrollments",
            schema: "core",
            columns: table => new
            {
                enrollment_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_id = table.Column<Guid>(type: "uuid", nullable: false),
                site_id = table.Column<Guid>(type: "uuid", nullable: false),
                participant_id = table.Column<Guid>(type: "uuid", nullable: false),
                subject_code = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                subject_code_normalized = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                enrollment_number = table.Column<int>(type: "integer", nullable: true),
                status_since_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                audit_block_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_enrollments", x => x.enrollment_id);
            });

        migrationBuilder.CreateTable(
            name: "study_enrollment_sequences",
            schema: "core",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_id = table.Column<Guid>(type: "uuid", nullable: false),
                last_number = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_study_enrollment_sequences", x => new { x.tenant_id, x.study_id });
            });

        migrationBuilder.CreateIndex(
            name: "IX_authority_audit_log_entries_tenant_id",
            schema: "core",
            table: "authority_audit_log_entries",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "UX_authority_audit_log_entries_tenant_entity_predecessor",
            schema: "core",
            table: "authority_audit_log_entries",
            columns: new[] { "tenant_id", "EntityName", "PredecessorHash" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_authority_grants_tenant_id",
            schema: "core",
            table: "authority_grants",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "UX_authority_grants_tenant_actor_capability_scope",
            schema: "core",
            table: "authority_grants",
            columns: new[] { "tenant_id", "actor_id", "capability", "scope_key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_enrollments_tenant_study",
            schema: "core",
            table: "enrollments",
            columns: new[] { "tenant_id", "study_id" });

        migrationBuilder.CreateIndex(
            name: "UX_enrollments_tenant_study_subject_code",
            schema: "core",
            table: "enrollments",
            columns: new[] { "tenant_id", "study_id", "subject_code_normalized" },
            unique: true);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("core", "authority_audit_log_entries"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("core", "authority_grants"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("core", "enrollments"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("core", "study_enrollment_sequences"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("core", "study_enrollment_sequences"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("core", "enrollments"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("core", "authority_grants"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("core", "authority_audit_log_entries"));

        migrationBuilder.DropTable(
            name: "authority_audit_log_entries",
            schema: "core");

        migrationBuilder.DropTable(
            name: "authority_grants",
            schema: "core");

        migrationBuilder.DropTable(
            name: "enrollments",
            schema: "core");

        migrationBuilder.DropTable(
            name: "study_enrollment_sequences",
            schema: "core");
    }
}
