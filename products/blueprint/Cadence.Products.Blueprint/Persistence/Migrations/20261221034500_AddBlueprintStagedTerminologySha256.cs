using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Blueprint.Persistence.Migrations;

/// <inheritdoc />
public partial class AddBlueprintStagedTerminologySha256 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "StagedTerminologySha256",
            schema: "blueprint",
            table: "blueprint_protocol_builds",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "StagedTerminologySha256",
            schema: "blueprint",
            table: "blueprint_protocol_builds");
    }
}
