using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Assure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAssureInspectionBinders : Migration
{
    private const string AppendOnlyTriggerSql = """
        CREATE OR REPLACE FUNCTION "assure".prevent_inspection_binder_mutation()
        RETURNS trigger
        LANGUAGE plpgsql
        AS $$
        BEGIN
            RAISE EXCEPTION 'assure.inspection_binders is append-only and immutable (KT001).'
                USING ERRCODE = 'KT001';
        END;
        $$;

        CREATE TRIGGER trg_assure_inspection_binders_immutable_ud
            BEFORE UPDATE OR DELETE ON "assure"."inspection_binders"
            FOR EACH ROW
            EXECUTE FUNCTION "assure".prevent_inspection_binder_mutation();

        CREATE TRIGGER trg_assure_inspection_binders_immutable_trunc
            BEFORE TRUNCATE ON "assure"."inspection_binders"
            FOR EACH STATEMENT
            EXECUTE FUNCTION "assure".prevent_inspection_binder_mutation();
        """;

    private const string DropAppendOnlyTriggerSql = """
        DROP TRIGGER IF EXISTS trg_assure_inspection_binders_immutable_trunc ON "assure"."inspection_binders";
        DROP TRIGGER IF EXISTS trg_assure_inspection_binders_immutable_ud ON "assure"."inspection_binders";
        DROP FUNCTION IF EXISTS "assure".prevent_inspection_binder_mutation();
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "inspection_binders",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                BinderCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                StudyCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Format = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CtqFactorCount = table.Column<int>(type: "integer", nullable: false),
                CapaCount = table.Column<int>(type: "integer", nullable: false),
                OpenCapaCount = table.Column<int>(type: "integer", nullable: false),
                IsStudyLocked = table.Column<bool>(type: "boolean", nullable: false),
                MerkleChainValid = table.Column<bool>(type: "boolean", nullable: false),
                VerifiedAuditEntries = table.Column<long>(type: "bigint", nullable: false),
                LatestKernelSealSequence = table.Column<long>(type: "bigint", nullable: false),
                MerkleRootSha256 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                BinderDigestSha256 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                PdfContentBytes = table.Column<byte[]>(type: "bytea", nullable: false),
                MerkleProofsJson = table.Column<string>(type: "text", nullable: false),
                LockCertificateRef = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                CasebookDigestsJson = table.Column<string>(type: "text", nullable: false),
                CsaManifestJson = table.Column<string>(type: "text", nullable: false),
                SignerActorId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                SignerDisplayName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                SignatureReceiptId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SignatureHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SignatureTokenId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AssembledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inspection_binders", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_inspection_binders_tenant_id_study_key_BinderCode",
            schema: "assure",
            table: "inspection_binders",
            columns: new[] { "tenant_id", "study_key", "BinderCode" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_inspection_binders_tenant_id_study_key_AssembledAtUtc",
            schema: "assure",
            table: "inspection_binders",
            columns: new[] { "tenant_id", "study_key", "AssembledAtUtc" });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "inspection_binders"));
        migrationBuilder.Sql(AppendOnlyTriggerSql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(DropAppendOnlyTriggerSql);
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "inspection_binders"));
        migrationBuilder.DropTable(name: "inspection_binders", schema: "assure");
    }
}
