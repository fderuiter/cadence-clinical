using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Beacon.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialBeaconSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "beacon");

        migrationBuilder.CreateTable(
            name: "audit_log_entries",
            schema: "beacon",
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
            name: "beacon_consent_records",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                TemplateCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ConsentRevision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Locale = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ComprehensionScore = table.Column<int>(type: "integer", nullable: false),
                LivenessTokenHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                DocumentDigestSha256 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SignatureReceiptId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                SignedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                WithdrawnAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beacon_consent_records", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "beacon_offline_submission_receipts",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ConsentRevision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                PayloadHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Locale = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CapturedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ConfirmedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beacon_offline_submission_receipts", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "beacon_reconsent_requirements",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                TemplateCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                RequiredRevision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                IsSatisfied = table.Column<bool>(type: "boolean", nullable: false),
                RequestedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                SatisfiedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beacon_reconsent_requirements", x => x.Id);
            });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "audit_log_entries"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "beacon_consent_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "beacon_offline_submission_receipts"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "beacon_reconsent_requirements"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "beacon_reconsent_requirements"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "beacon_offline_submission_receipts"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "beacon_consent_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "audit_log_entries"));

        migrationBuilder.DropTable(name: "beacon_reconsent_requirements", schema: "beacon");
        migrationBuilder.DropTable(name: "beacon_offline_submission_receipts", schema: "beacon");
        migrationBuilder.DropTable(name: "beacon_consent_records", schema: "beacon");
        migrationBuilder.DropTable(name: "audit_log_entries", schema: "beacon");
    }
}
