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

        // Temporarily lift FORCE ROW LEVEL SECURITY inside this transactional migration so a
        // NOSUPERUSER NOBYPASSRLS schema-owner migration role (ADR-2250) can downgrade pre-existing
        // essential documents lacking verified blobs/server sign-off across all tenants and append
        // Merkle-chained audit entries, then restore FORCE before committing.
        migrationBuilder.Sql(
            """
            ALTER TABLE atlas.atlas_essential_document_records NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE atlas.audit_log_entries NO FORCE ROW LEVEL SECURITY;

            DO $$
            DECLARE
                rec RECORD;
                v_reason CONSTANT text := 'Migration 20270102065432: downgraded legacy pre-Part-11 essential document lacking verified blob and server-issued sign-off to LEGACY_UNVERIFIED and cleared unverified signature fields.'; -- deid-ignore: EF Core migration timestamp ID, not a telephone/fax number
                v_actor CONSTANT text := 'migration:20270102065432_AddAtlasEssentialDocumentBlobStorageAndDraftDefault';
                v_action CONSTANT text := 'MIGRATE_DOWNGRADE_LEGACY_UNVERIFIED_DOCUMENT';
                v_entity_name CONSTANT text := 'AtlasEssentialDocumentRecord';
                v_ts timestamptz;
                v_ts_iso text;
                v_predecessor text;
                v_next_version bigint;
                v_changes_json text;
                v_raw_block text;
                v_block_hash text;
            BEGIN
                FOR rec IN
                    SELECT r."Id",
                           r.tenant_id,
                           r."Status",
                           r."Signer",
                           r."SignedAtUtc",
                           r."SignatureReceiptId",
                           r."SignatureManifestation",
                           r."VersionIndex"
                    FROM atlas.atlas_essential_document_records AS r
                    WHERE NOT EXISTS (
                        SELECT 1
                        FROM atlas.atlas_essential_document_blobs AS b
                        WHERE b.tenant_id = r.tenant_id
                          AND b.document_id = r."Id"
                    )
                    AND (
                        UPPER(r."Status") IN ('APPROVED', 'FILED', 'FINAL')
                        OR r."Signer" IS NOT NULL
                        OR r."SignedAtUtc" IS NOT NULL
                        OR r."SignatureReceiptId" IS NOT NULL
                        OR r."SignatureManifestation" IS NOT NULL
                    )
                    ORDER BY r.tenant_id, r."FiledAtUtc", r."Id"
                LOOP
                    SELECT e."BlockHash", e."VersionIndex" + 1
                    INTO v_predecessor, v_next_version
                    FROM atlas.audit_log_entries AS e
                    WHERE e.tenant_id = rec.tenant_id
                      AND e."EntityName" = v_entity_name
                      AND NOT EXISTS (
                          SELECT 1
                          FROM atlas.audit_log_entries AS sub
                          WHERE sub.tenant_id = e.tenant_id
                            AND sub."EntityName" = e."EntityName"
                            AND sub."PredecessorHash" = e."BlockHash"
                      )
                    ORDER BY e."Timestamp" DESC, e."VersionIndex" DESC, e."Id" DESC
                    LIMIT 1;

                    IF NOT FOUND THEN
                        v_predecessor := '';
                        v_next_version := 1;
                    END IF;

                    v_ts := date_trunc('microseconds', clock_timestamp() AT TIME ZONE 'UTC') AT TIME ZONE 'UTC';
                    v_ts_iso := to_char(v_ts AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"0Z"');

                    v_changes_json := jsonb_build_object(
                        'document_id', rec."Id",
                        'previous_status', rec."Status",
                        'new_status', 'LEGACY_UNVERIFIED',
                        'cleared_signer', rec."Signer",
                        'cleared_signed_at_utc', rec."SignedAtUtc",
                        'cleared_signature_receipt_id', rec."SignatureReceiptId",
                        'cleared_signature_manifestation', rec."SignatureManifestation",
                        'previous_version_index', rec."VersionIndex",
                        'new_version_index', rec."VersionIndex" + 1
                    )::text;

                    v_raw_block := v_entity_name || '|' || rec."Id"::text || '|' || v_action || '|' || v_ts_iso || '|' || v_actor || '|' || v_next_version::text || '|' || v_changes_json || '|' || v_predecessor;
                    v_block_hash := encode(sha256(convert_to(v_raw_block, 'UTF8')), 'hex');

                    INSERT INTO atlas.audit_log_entries (
                        "Id",
                        tenant_id,
                        "EntityName",
                        "EntityId",
                        "Action",
                        "Timestamp",
                        "UserId",
                        "ReasonForChange",
                        "VersionIndex",
                        "ChangesJson",
                        "PredecessorHash",
                        "BlockHash"
                    )
                    VALUES (
                        gen_random_uuid(),
                        rec.tenant_id,
                        v_entity_name,
                        rec."Id"::text,
                        v_action,
                        v_ts,
                        v_actor,
                        v_reason,
                        v_next_version,
                        v_changes_json,
                        v_predecessor,
                        v_block_hash
                    );

                    UPDATE atlas.atlas_essential_document_records
                    SET "Status" = 'LEGACY_UNVERIFIED',
                        "Signer" = NULL,
                        "SignedAtUtc" = NULL,
                        "SignatureReceiptId" = NULL,
                        "SignatureManifestation" = NULL,
                        "ReasonForChange" = v_reason,
                        "AuditBlockHash" = v_block_hash,
                        "VersionIndex" = rec."VersionIndex" + 1
                    WHERE "Id" = rec."Id"
                      AND tenant_id = rec.tenant_id;
                END LOOP;
            END $$;

            ALTER TABLE atlas.audit_log_entries FORCE ROW LEVEL SECURITY;
            ALTER TABLE atlas.atlas_essential_document_records FORCE ROW LEVEL SECURITY;
            """);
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
