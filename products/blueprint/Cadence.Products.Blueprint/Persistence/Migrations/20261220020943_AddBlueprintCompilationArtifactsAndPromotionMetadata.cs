using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Blueprint.Persistence.Migrations;

/// <inheritdoc />
public partial class AddBlueprintCompilationArtifactsAndPromotionMetadata : Migration
{
    private const string Schema = BlueprintDbContext.BlueprintSchemaName;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "KernelProtocolVersionId",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "KernelProtocolVersionNumber",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "PromotedAtUtc",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PromotedBy",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PromotionSignatureTokenId",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PromotionAuditBlockHash",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CanonicalUsdmSha256",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OpenRosaSha256",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "DdfIrSha256",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OdmXmlSha256",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "blueprint_compilation_artifacts",
            schema: Schema,
            columns: table => new
            {
                BuildId = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                CanonicalUsdmJson = table.Column<string>(type: "text", nullable: false),
                OpenRosaXml = table.Column<string>(type: "text", nullable: true),
                DdfIrJson = table.Column<string>(type: "text", nullable: true),
                OdmXml = table.Column<string>(type: "text", nullable: true),
                ImportNotesJson = table.Column<string>(type: "text", nullable: false, defaultValue: "[]"),
                StagedConceptsJson = table.Column<string>(type: "text", nullable: false, defaultValue: "[]"),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_blueprint_compilation_artifacts", x => x.BuildId);
                table.ForeignKey(
                    name: "FK_blueprint_compilation_artifacts_blueprint_protocol_builds_B~",
                    column: x => x.BuildId,
                    principalSchema: Schema,
                    principalTable: "blueprint_protocol_builds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_blueprint_compilation_artifacts_tenant_id_study_key",
            schema: Schema,
            table: "blueprint_compilation_artifacts",
            columns: ["tenant_id", "study_key"]);

        migrationBuilder.CreateIndex(
            name: "IX_blueprint_protocol_builds_tenant_id_study_key_KernelProtoco~",
            schema: Schema,
            table: "blueprint_protocol_builds",
            columns: ["tenant_id", "study_key", "KernelProtocolVersionId"]);

        migrationBuilder.CreateIndex(
            name: "IX_blueprint_protocol_builds_tenant_id_study_key_ProtocolVers~1",
            schema: Schema,
            table: "blueprint_protocol_builds",
            columns: ["tenant_id", "study_key", "ProtocolVersion", "CompiledAtUtc"]);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, "blueprint_compilation_artifacts"));

        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION blueprint.enforce_blueprint_compilation_artifacts_immutable()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $$
            BEGIN
                RAISE EXCEPTION 'blueprint.blueprint_compilation_artifacts rows are immutable (21 CFR Part 11)'
                    USING ERRCODE = '23000';
            END;
            $$;

            DROP TRIGGER IF EXISTS blueprint_compilation_artifacts_immutable ON blueprint.blueprint_compilation_artifacts;
            CREATE TRIGGER blueprint_compilation_artifacts_immutable
                BEFORE UPDATE OR DELETE ON blueprint.blueprint_compilation_artifacts
                FOR EACH ROW
                EXECUTE FUNCTION blueprint.enforce_blueprint_compilation_artifacts_immutable();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS blueprint_compilation_artifacts_immutable ON blueprint.blueprint_compilation_artifacts;
            DROP FUNCTION IF EXISTS blueprint.enforce_blueprint_compilation_artifacts_immutable();
            """);

        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn(Schema, "blueprint_compilation_artifacts"));

        migrationBuilder.DropTable(
            name: "blueprint_compilation_artifacts",
            schema: Schema);

        migrationBuilder.DropIndex(
            name: "IX_blueprint_protocol_builds_tenant_id_study_key_KernelProtoco~",
            schema: Schema,
            table: "blueprint_protocol_builds");

        migrationBuilder.DropIndex(
            name: "IX_blueprint_protocol_builds_tenant_id_study_key_ProtocolVers~1",
            schema: Schema,
            table: "blueprint_protocol_builds");

        migrationBuilder.DropColumn(name: "OdmXmlSha256", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "DdfIrSha256", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "OpenRosaSha256", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "CanonicalUsdmSha256", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "PromotionAuditBlockHash", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "PromotionSignatureTokenId", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "PromotedBy", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "PromotedAtUtc", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "KernelProtocolVersionNumber", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "KernelProtocolVersionId", schema: Schema, table: "blueprint_protocol_builds");
    }
}
