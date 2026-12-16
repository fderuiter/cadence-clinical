using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Beacon.Persistence.Migrations;

/// <inheritdoc />
public partial class AddBeaconParticipantEligibilityAndTemplates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "LivenessAttestedBy",
            schema: "beacon",
            table: "beacon_consent_records",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LivenessMode",
            schema: "beacon",
            table: "beacon_consent_records",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValue: "camera");

        migrationBuilder.AddColumn<decimal>(
            name: "LivenessScore",
            schema: "beacon",
            table: "beacon_consent_records",
            type: "numeric(5,4)",
            precision: 5,
            scale: 4,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "beacon_consent_templates",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                TemplateCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ConsentRevision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Locale = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ProtocolVersion = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                DocumentDigestSha256 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                MinimumComprehensionScore = table.Column<int>(type: "integer", nullable: false),
                RequiresReconsent = table.Column<bool>(type: "boolean", nullable: false),
                PublishedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                TemplateTitle = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ChangeSummary = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                ClausesJson = table.Column<string>(type: "jsonb", nullable: false),
                ComprehensionQuestionsJson = table.Column<string>(type: "jsonb", nullable: false),
                ComprehensionAnswerKeyJson = table.Column<string>(type: "jsonb", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beacon_consent_templates", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "beacon_participant_eligibilities",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                is_withdrawn = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                withdrawn_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                withdrawal_reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                is_eligible = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                revoked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revocation_reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beacon_participant_eligibilities", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_beacon_consent_templates_tenant_id_study_key_TemplateCode_C~",
            schema: "beacon",
            table: "beacon_consent_templates",
            columns: new[] { "tenant_id", "study_key", "TemplateCode", "ConsentRevision", "Locale" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_beacon_participant_eligibilities_tenant_id_study_key_partic~",
            schema: "beacon",
            table: "beacon_participant_eligibilities",
            columns: new[] { "tenant_id", "study_key", "participant_key" },
            unique: true);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "beacon_consent_templates"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "beacon_participant_eligibilities"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "beacon_participant_eligibilities"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "beacon_consent_templates"));

        migrationBuilder.DropTable(
            name: "beacon_consent_templates",
            schema: "beacon");

        migrationBuilder.DropTable(
            name: "beacon_participant_eligibilities",
            schema: "beacon");

        migrationBuilder.DropColumn(
            name: "LivenessAttestedBy",
            schema: "beacon",
            table: "beacon_consent_records");

        migrationBuilder.DropColumn(
            name: "LivenessMode",
            schema: "beacon",
            table: "beacon_consent_records");

        migrationBuilder.DropColumn(
            name: "LivenessScore",
            schema: "beacon",
            table: "beacon_consent_records");
    }
}
