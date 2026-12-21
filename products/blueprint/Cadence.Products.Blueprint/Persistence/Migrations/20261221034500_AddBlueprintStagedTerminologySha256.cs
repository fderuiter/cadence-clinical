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

        migrationBuilder.Sql(
            """
            UPDATE blueprint.blueprint_protocol_builds AS b
            SET "StagedTerminologySha256" = encode(sha256(convert_to(a."StagedTerminologyJson", 'UTF8')), 'hex')
            FROM blueprint.blueprint_compilation_artifacts AS a
            WHERE a.tenant_id = b.tenant_id
              AND a."BuildId" = b."Id"
              AND b."StagedTerminologySha256" IS NULL;
            """);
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
