using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Blueprint.Persistence.Migrations;

/// <inheritdoc />
public partial class AlignBlueprintAuditLogAndMetadata : Migration
{
    private const string Schema = BlueprintDbContext.BlueprintSchemaName;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ChangesJson",
            schema: Schema,
            table: "audit_log_entries",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "VersionIndex",
            schema: Schema,
            table: "audit_log_entries",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<string>(
            name: "CompiledFormId",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CompiledFormHash",
            schema: Schema,
            table: "blueprint_protocol_builds",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SimulationReportArtifactId",
            schema: Schema,
            table: "blueprint_amendment_impacts",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SimulationReportArtifactVersionId",
            schema: Schema,
            table: "blueprint_amendment_impacts",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SimulationResultHash",
            schema: Schema,
            table: "blueprint_amendment_impacts",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "MaskedDependentsCount",
            schema: Schema,
            table: "blueprint_amendment_impacts",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "StructuralDiffCount",
            schema: Schema,
            table: "blueprint_amendment_impacts",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "AffectedParticipantCount",
            schema: Schema,
            table: "blueprint_amendment_impacts",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ReconsentParticipantCount",
            schema: Schema,
            table: "blueprint_amendment_impacts",
            type: "integer",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "ReconsentParticipantCount", schema: Schema, table: "blueprint_amendment_impacts");
        migrationBuilder.DropColumn(name: "AffectedParticipantCount", schema: Schema, table: "blueprint_amendment_impacts");
        migrationBuilder.DropColumn(name: "StructuralDiffCount", schema: Schema, table: "blueprint_amendment_impacts");
        migrationBuilder.DropColumn(name: "MaskedDependentsCount", schema: Schema, table: "blueprint_amendment_impacts");
        migrationBuilder.DropColumn(name: "SimulationResultHash", schema: Schema, table: "blueprint_amendment_impacts");
        migrationBuilder.DropColumn(name: "SimulationReportArtifactVersionId", schema: Schema, table: "blueprint_amendment_impacts");
        migrationBuilder.DropColumn(name: "SimulationReportArtifactId", schema: Schema, table: "blueprint_amendment_impacts");
        migrationBuilder.DropColumn(name: "CompiledFormHash", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "CompiledFormId", schema: Schema, table: "blueprint_protocol_builds");
        migrationBuilder.DropColumn(name: "VersionIndex", schema: Schema, table: "audit_log_entries");
        migrationBuilder.DropColumn(name: "ChangesJson", schema: Schema, table: "audit_log_entries");
    }
}
