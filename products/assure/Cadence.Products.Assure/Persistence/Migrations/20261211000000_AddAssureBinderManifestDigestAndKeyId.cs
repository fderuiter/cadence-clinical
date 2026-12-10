using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Assure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAssureBinderManifestDigestAndKeyId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ManifestDigestSha256",
            schema: "assure",
            table: "inspection_binders",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SignatureKeyId",
            schema: "assure",
            table: "inspection_binders",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ManifestDigestSha256",
            schema: "assure",
            table: "inspection_binders");

        migrationBuilder.DropColumn(
            name: "SignatureKeyId",
            schema: "assure",
            table: "inspection_binders");
    }
}
