using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Atlas.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAtlasEssentialDocumentBlobStorageAndDraftDefault : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Status",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "DRAFT",
            oldClrType: typeof(string),
            oldType: "character varying(32)",
            oldMaxLength: 32,
            oldDefaultValue: "APPROVED");

        migrationBuilder.CreateTable(
            name: "atlas_essential_document_blobs",
            schema: "atlas",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                document_id = table.Column<Guid>(type: "uuid", nullable: false),
                storage_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ContentType = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                Sha256Digest = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ContentBytes = table.Column<byte[]>(type: "bytea", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_atlas_essential_document_blobs", x => x.Id);
                table.ForeignKey(
                    name: "FK_atlas_essential_document_blobs_atlas_essential_document_rec~",
                    column: x => x.document_id,
                    principalSchema: "atlas",
                    principalTable: "atlas_essential_document_records",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_atlas_essential_document_blobs_document_id",
            schema: "atlas",
            table: "atlas_essential_document_blobs",
            column: "document_id");

        migrationBuilder.CreateIndex(
            name: "IX_atlas_essential_document_blobs_tenant_id_document_id",
            schema: "atlas",
            table: "atlas_essential_document_blobs",
            columns: new[] { "tenant_id", "document_id" });

        migrationBuilder.CreateIndex(
            name: "IX_atlas_essential_document_blobs_tenant_id_storage_key",
            schema: "atlas",
            table: "atlas_essential_document_blobs",
            columns: new[] { "tenant_id", "storage_key" },
            unique: true);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("atlas", "atlas_essential_document_blobs"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("atlas", "atlas_essential_document_blobs"));

        migrationBuilder.DropTable(
            name: "atlas_essential_document_blobs",
            schema: "atlas");

        migrationBuilder.AlterColumn<string>(
            name: "Status",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "APPROVED",
            oldClrType: typeof(string),
            oldType: "character varying(32)",
            oldMaxLength: 32,
            oldDefaultValue: "DRAFT");
    }
}
