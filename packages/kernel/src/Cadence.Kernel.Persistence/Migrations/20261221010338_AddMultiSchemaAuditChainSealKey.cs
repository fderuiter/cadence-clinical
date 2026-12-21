using Cadence.Kernel.Persistence.Commands;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <summary>
/// Backfills <c>chain_id</c> on <c>kernel.audit_chain_seals</c>, enforces <c>NOT NULL</c>, and replaces the
/// <c>(tenant_id, sequence)</c> unique index with <c>(tenant_id, chain_id, sequence)</c> so Kernel, Core, and all
/// 8 product audit chains can be sealed independently under forced Tenant RLS and insert-only <c>KA001</c> guards
/// (<c>PLAT-FEAT-703</c> Req 5).
/// </summary>
public partial class AddMultiSchemaAuditChainSealKey : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropInsertOnlyGuards("kernel", "audit_chain_seals");

        migrationBuilder.Sql("""
            DO $$
            DECLARE
                v_tenant_id uuid;
            BEGIN
                FOR v_tenant_id IN SELECT kernel.tenant_ids() LOOP
                    PERFORM pg_catalog.set_config('cadence.tenant_id', v_tenant_id::text, true);
                    UPDATE kernel.audit_chain_seals
                    SET chain_id = 'kernel.audit.' || lower(tenant_id::text)
                    WHERE tenant_id = v_tenant_id
                      AND (chain_id IS NULL OR btrim(chain_id) = '');
                END LOOP;
                PERFORM pg_catalog.set_config('cadence.tenant_id', '', true);
            END $$;
            """);

        migrationBuilder.DropIndex(
            name: "IX_audit_chain_seals_tenant_id_sequence",
            schema: "kernel",
            table: "audit_chain_seals");

        migrationBuilder.AlterColumn<string>(
            name: "chain_id",
            schema: "kernel",
            table: "audit_chain_seals",
            type: "character varying(128)",
            maxLength: 128,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "character varying(128)",
            oldMaxLength: 128,
            oldNullable: true);

        migrationBuilder.CreateInsertOnlyGuards("kernel", "audit_chain_seals");

        migrationBuilder.CreateIndex(
            name: "IX_audit_chain_seals_tenant_id_chain_id_sequence",
            schema: "kernel",
            table: "audit_chain_seals",
            columns: new[] { "tenant_id", "chain_id", "sequence" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_audit_chain_seals_tenant_id_chain_id_sequence",
            schema: "kernel",
            table: "audit_chain_seals");

        migrationBuilder.AlterColumn<string>(
            name: "chain_id",
            schema: "kernel",
            table: "audit_chain_seals",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(128)",
            oldMaxLength: 128);

        migrationBuilder.CreateIndex(
            name: "IX_audit_chain_seals_tenant_id_sequence",
            schema: "kernel",
            table: "audit_chain_seals",
            columns: new[] { "tenant_id", "sequence" },
            unique: true);
    }
}
