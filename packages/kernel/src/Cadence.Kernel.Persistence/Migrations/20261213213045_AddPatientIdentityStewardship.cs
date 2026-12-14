using System;

using Cadence.Kernel.Persistence.IdentityVault;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddPatientIdentityStewardship : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "identifier_types",
            schema: "kernel",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                regex_pattern = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                check_digit_algorithm = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                uniqueness_scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                min_search_length = table.Column<int>(type: "integer", nullable: false, defaultValue: 3),
                is_required_for_registration = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_identifier_types", x => x.id);
                table.UniqueConstraint("AK_identifier_types_tenant_id_id", x => new { x.tenant_id, x.id });
                table.ForeignKey(
                    name: "FK_identifier_types_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "patient_moved_links",
            schema: "kernel",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                record_kind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                record_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_participant_id = table.Column<Guid>(type: "uuid", nullable: false),
                to_participant_id = table.Column<Guid>(type: "uuid", nullable: false),
                moved_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                moved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_patient_moved_links", x => x.id);
                table.ForeignKey(
                    name: "FK_patient_moved_links_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_identifier_types_tenant_id_code",
            schema: "kernel",
            table: "identifier_types",
            columns: new[] { "tenant_id", "code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_patient_moved_links_tenant_id_from_participant_id",
            schema: "kernel",
            table: "patient_moved_links",
            columns: new[] { "tenant_id", "from_participant_id" });

        migrationBuilder.CreateIndex(
            name: "IX_patient_moved_links_tenant_id_to_participant_id",
            schema: "kernel",
            table: "patient_moved_links",
            columns: new[] { "tenant_id", "to_participant_id" });

        migrationBuilder.EnableTenantIsolation(
            "kernel",
            "identifier_types",
            "patient_moved_links");

        migrationBuilder.CreatePatientIdentityVault();
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPatientIdentityVault();

        migrationBuilder.DisableTenantIsolation(
            "kernel",
            "identifier_types",
            "patient_moved_links");

        migrationBuilder.DropTable(
            name: "identifier_types",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "patient_moved_links",
            schema: "kernel");
    }
}
