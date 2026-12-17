using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Beacon.Persistence.Migrations;

/// <inheritdoc />
public partial class AddBeaconConsentDisclosureAuditRecords : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "consent_disclosure_audit_records",
            schema: "beacon",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: true),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                audit_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                delegated_client_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                recipient_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                policy_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                policy_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                purpose_of_use = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                consent_directive_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                data_categories_json = table.Column<string>(type: "jsonb", nullable: true),
                denial_code = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                reason_for_change = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                evaluated_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                predecessor_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                block_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                created_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_consent_disclosure_audit_records", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_consent_disclosure_audit_records_tenant_id_study_key_evalua~",
            schema: "beacon",
            table: "consent_disclosure_audit_records",
            columns: new[] { "tenant_id", "study_key", "evaluated_at_utc" });

        migrationBuilder.CreateIndex(
            name: "IX_consent_disclosure_audit_records_tenant_id_study_key_site_k~",
            schema: "beacon",
            table: "consent_disclosure_audit_records",
            columns: new[] { "tenant_id", "study_key", "site_key", "participant_key" });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "consent_disclosure_audit_records"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "consent_disclosure_audit_records"));

        migrationBuilder.DropTable(
            name: "consent_disclosure_audit_records",
            schema: "beacon");
    }
}
