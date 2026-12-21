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

        // Temporarily lift FORCE ROW LEVEL SECURITY inside this transactional migration so a
        // NOSUPERUSER NOBYPASSRLS schema-owner migration role (ADR-2250) backfills existing builds
        // across all tenants when no tenant GUC is set, then restore FORCE before committing.
        migrationBuilder.Sql(
            """
            ALTER TABLE blueprint.blueprint_protocol_builds NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE blueprint.blueprint_compilation_artifacts NO FORCE ROW LEVEL SECURITY;

            UPDATE blueprint.blueprint_protocol_builds AS b
            SET "StagedTerminologySha256" = encode(sha256(convert_to(a."StagedTerminologyJson", 'UTF8')), 'hex')
            FROM blueprint.blueprint_compilation_artifacts AS a
            WHERE a.tenant_id = b.tenant_id
              AND a."BuildId" = b."Id"
              AND b."StagedTerminologySha256" IS NULL;

            ALTER TABLE blueprint.blueprint_compilation_artifacts FORCE ROW LEVEL SECURITY;
            ALTER TABLE blueprint.blueprint_protocol_builds FORCE ROW LEVEL SECURITY;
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
