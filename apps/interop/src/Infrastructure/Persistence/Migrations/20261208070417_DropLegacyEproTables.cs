using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class DropLegacyEproTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "epro_defeated_submissions");

        migrationBuilder.DropTable(
            name: "epro_quarantined_submissions");

        migrationBuilder.DropTable(
            name: "epro_submissions");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "epro_defeated_submissions",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                AnswersJson = table.Column<string>(type: "jsonb", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DeviceTimestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DiaryId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                OfflineSyncMarkersJson = table.Column<string>(type: "jsonb", nullable: false),
                Status = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SubjectId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                _version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_epro_defeated_submissions", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "epro_quarantined_submissions",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                AnswersJson = table.Column<string>(type: "jsonb", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DeviceTimestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DiaryId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                OfflineSyncMarkersJson = table.Column<string>(type: "jsonb", nullable: false),
                OriginalAnswersJson = table.Column<string>(type: "jsonb", nullable: false),
                Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                SubjectId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                TriageHistoryJson = table.Column<string>(type: "jsonb", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ValidationErrorsJson = table.Column<string>(type: "jsonb", nullable: false),
                _version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_epro_quarantined_submissions", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "epro_submissions",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                AnswersJson = table.Column<string>(type: "jsonb", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                DeviceTimestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DiaryId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                OfflineSyncMarkersJson = table.Column<string>(type: "jsonb", nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                ServerTimestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                SubjectId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SyncStatus = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                VersionIndex = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_epro_submissions", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_epro_defeated_submissions_DiaryId",
            table: "epro_defeated_submissions",
            column: "DiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_epro_defeated_submissions_SubjectId",
            table: "epro_defeated_submissions",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_epro_defeated_submissions_tenant_id",
            table: "epro_defeated_submissions",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_epro_quarantined_submissions_DeviceTimestamp",
            table: "epro_quarantined_submissions",
            column: "DeviceTimestamp");

        migrationBuilder.CreateIndex(
            name: "IX_epro_quarantined_submissions_DiaryId",
            table: "epro_quarantined_submissions",
            column: "DiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_epro_quarantined_submissions_SubjectId",
            table: "epro_quarantined_submissions",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_epro_quarantined_submissions_tenant_id",
            table: "epro_quarantined_submissions",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_epro_submissions_DeviceTimestamp",
            table: "epro_submissions",
            column: "DeviceTimestamp");

        migrationBuilder.CreateIndex(
            name: "IX_epro_submissions_DiaryId",
            table: "epro_submissions",
            column: "DiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_epro_submissions_SubjectId",
            table: "epro_submissions",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_epro_submissions_tenant_id",
            table: "epro_submissions",
            column: "tenant_id");
    }
}
