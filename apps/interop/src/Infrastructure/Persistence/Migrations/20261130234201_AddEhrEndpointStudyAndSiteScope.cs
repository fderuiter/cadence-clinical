using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddEhrEndpointStudyAndSiteScope : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SiteId",
            table: "ehr_endpoints",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "StudyId",
            table: "ehr_endpoints",
            type: "character varying(255)",
            maxLength: 255,
            nullable: false,
            defaultValue: "");

        migrationBuilder.CreateIndex(
            name: "IX_ehr_endpoints_SiteId",
            table: "ehr_endpoints",
            column: "SiteId");

        migrationBuilder.CreateIndex(
            name: "IX_ehr_endpoints_StudyId",
            table: "ehr_endpoints",
            column: "StudyId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ehr_endpoints_SiteId",
            table: "ehr_endpoints");

        migrationBuilder.DropIndex(
            name: "IX_ehr_endpoints_StudyId",
            table: "ehr_endpoints");

        migrationBuilder.DropColumn(
            name: "SiteId",
            table: "ehr_endpoints");

        migrationBuilder.DropColumn(
            name: "StudyId",
            table: "ehr_endpoints");
    }
}
