using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Beacon.Persistence.Migrations;

/// <inheritdoc />
public partial class AddBeaconDurableEproTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "beacon_epro_defeated_submissions",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                DiaryId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                winning_submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceTimestampUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AnswersJson = table.Column<string>(type: "jsonb", nullable: false),
                OfflineSyncMarkersJson = table.Column<string>(type: "jsonb", nullable: false),
                Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beacon_epro_defeated_submissions", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "beacon_epro_quarantined_submissions",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                DiaryId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                DeviceTimestampUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AnswersJson = table.Column<string>(type: "jsonb", nullable: false),
                OriginalAnswersJson = table.Column<string>(type: "jsonb", nullable: false),
                OfflineSyncMarkersJson = table.Column<string>(type: "jsonb", nullable: false),
                ValidationErrorsJson = table.Column<string>(type: "jsonb", nullable: false),
                Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TriageHistoryJson = table.Column<string>(type: "jsonb", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beacon_epro_quarantined_submissions", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "beacon_epro_submissions",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                DiaryId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ConsentRevision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DeviceTimestampUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ServerTimestampUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AnswersJson = table.Column<string>(type: "jsonb", nullable: false),
                OfflineSyncMarkersJson = table.Column<string>(type: "jsonb", nullable: false),
                SyncStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beacon_epro_submissions", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_beacon_epro_defeated_submissions_tenant_id_study_key_partic~",
            schema: "beacon",
            table: "beacon_epro_defeated_submissions",
            columns: new[] { "tenant_id", "study_key", "participant_key", "DiaryId" });

        migrationBuilder.CreateIndex(
            name: "IX_beacon_epro_quarantined_submissions_tenant_id_study_key_par~",
            schema: "beacon",
            table: "beacon_epro_quarantined_submissions",
            columns: new[] { "tenant_id", "study_key", "participant_key", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_beacon_epro_submissions_tenant_id_participant_key_Idempoten~",
            schema: "beacon",
            table: "beacon_epro_submissions",
            columns: new[] { "tenant_id", "participant_key", "IdempotencyKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_beacon_epro_submissions_tenant_id_study_key_participant_key~",
            schema: "beacon",
            table: "beacon_epro_submissions",
            columns: new[] { "tenant_id", "study_key", "participant_key", "DiaryId" });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "beacon_epro_submissions"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "beacon_epro_quarantined_submissions"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "beacon_epro_defeated_submissions"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "beacon_epro_defeated_submissions"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "beacon_epro_quarantined_submissions"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "beacon_epro_submissions"));

        migrationBuilder.DropTable(
            name: "beacon_epro_defeated_submissions",
            schema: "beacon");

        migrationBuilder.DropTable(
            name: "beacon_epro_quarantined_submissions",
            schema: "beacon");

        migrationBuilder.DropTable(
            name: "beacon_epro_submissions",
            schema: "beacon");
    }
}
