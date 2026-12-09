using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Folio.Persistence.Migrations;

/// <inheritdoc />
public partial class AddFolioSignatureTokensAndDecoupleESourceFormFk : Migration
{
    private static readonly string[] TenantStudySourceExternal = ["tenant_id", "study_key", "SourceSystem", "ExternalRecordId"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: FolioDbContext.FolioSchemaName);

        migrationBuilder.CreateGxPProductSignatureTokens(FolioDbContext.FolioSchemaName);

        migrationBuilder.Sql(
            """
            ALTER TABLE folio.folio_esource_attestations
                DROP CONSTRAINT IF EXISTS "FK_folio_esource_attestations_folio_form_records_form_id";
            """);

        migrationBuilder.Sql(
            """
            DROP INDEX IF EXISTS folio."IX_folio_esource_attestations_form_id";
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_folio_esource_attestations_tenant_id_study_key_SourceSystem_ExternalRecordId"
                ON folio.folio_esource_attestations (tenant_id, study_key, "SourceSystem", "ExternalRecordId");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "consumed_signature_tokens", schema: FolioDbContext.FolioSchemaName);

        migrationBuilder.DropIndex(
            name: "IX_folio_esource_attestations_tenant_id_study_key_SourceSystem_ExternalRecordId",
            schema: FolioDbContext.FolioSchemaName,
            table: "folio_esource_attestations");

        migrationBuilder.CreateIndex(
            name: "IX_folio_esource_attestations_form_id",
            schema: FolioDbContext.FolioSchemaName,
            table: "folio_esource_attestations",
            column: "form_id");

        migrationBuilder.AddForeignKey(
            name: "FK_folio_esource_attestations_folio_form_records_form_id",
            schema: FolioDbContext.FolioSchemaName,
            table: "folio_esource_attestations",
            column: "form_id",
            principalSchema: FolioDbContext.FolioSchemaName,
            principalTable: "folio_form_records",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }
}
