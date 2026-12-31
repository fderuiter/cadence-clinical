using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Atlas.Persistence.Migrations;

/// <summary>
/// Adds nullable <c>ReportedBy</c> and <c>SignatureReceiptId</c> columns to
/// <c>atlas.atlas_monitoring_visit_records</c> to persist 21 CFR Part 11 e-signature metadata
/// when a monitoring visit report is filed.
/// </summary>
public sealed partial class AddAtlasMonitoringVisitSignatureColumns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ReportedBy",
            schema: "atlas",
            table: "atlas_monitoring_visit_records",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SignatureReceiptId",
            schema: "atlas",
            table: "atlas_monitoring_visit_records",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ReportedBy",
            schema: "atlas",
            table: "atlas_monitoring_visit_records");

        migrationBuilder.DropColumn(
            name: "SignatureReceiptId",
            schema: "atlas",
            table: "atlas_monitoring_visit_records");
    }
}
