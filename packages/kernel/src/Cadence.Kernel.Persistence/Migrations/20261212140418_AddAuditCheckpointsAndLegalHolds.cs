using System;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAuditCheckpointsAndLegalHolds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "algorithm",
            schema: "kernel",
            table: "audit_chain_seals",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "chain_id",
            schema: "kernel",
            table: "audit_chain_seals",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "cutoff_at_utc",
            schema: "kernel",
            table: "audit_chain_seals",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "envelope_version",
            schema: "kernel",
            table: "audit_chain_seals",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "key_id",
            schema: "kernel",
            table: "audit_chain_seals",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "signature_base64",
            schema: "kernel",
            table: "audit_chain_seals",
            type: "character varying(2048)",
            maxLength: 2048,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "disposition_decisions",
            schema: "kernel",
            columns: table => new
            {
                decision_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                scope_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                record_class = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                operation = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                decision = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                decided_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                hold_summary_json = table.Column<string>(type: "jsonb", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_disposition_decisions", x => x.decision_id);
            });

        migrationBuilder.CreateTable(
            name: "legal_holds",
            schema: "kernel",
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                hold_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                scope_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_legal_holds", x => x.event_id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_disposition_decisions_tenant_id_decided_at_utc",
            schema: "kernel",
            table: "disposition_decisions",
            columns: new[] { "tenant_id", "decided_at_utc" });

        migrationBuilder.CreateIndex(
            name: "IX_disposition_decisions_tenant_id_record_class_scope_key",
            schema: "kernel",
            table: "disposition_decisions",
            columns: new[] { "tenant_id", "record_class", "scope_key" });

        migrationBuilder.CreateIndex(
            name: "IX_legal_holds_tenant_id_hold_id_status",
            schema: "kernel",
            table: "legal_holds",
            columns: new[] { "tenant_id", "hold_id", "status" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_legal_holds_tenant_id_recorded_at_utc",
            schema: "kernel",
            table: "legal_holds",
            columns: new[] { "tenant_id", "recorded_at_utc" });

        migrationBuilder.CreateIndex(
            name: "IX_legal_holds_tenant_id_scope_scope_key",
            schema: "kernel",
            table: "legal_holds",
            columns: new[] { "tenant_id", "scope", "scope_key" });

        migrationBuilder.EnableTenantIsolation("kernel", "legal_holds", "disposition_decisions");
        migrationBuilder.CreateInsertOnlyGuards("kernel", "legal_holds", "disposition_decisions");

        migrationBuilder.Sql("""
            DO $$
            DECLARE
                v_tenant_id uuid;
            BEGIN
                FOR v_tenant_id IN SELECT kernel.tenant_ids() LOOP
                    PERFORM pg_catalog.set_config('cadence.tenant_id', v_tenant_id::text, true);
                    INSERT INTO kernel.legal_holds (
                        event_id,
                        hold_id,
                        tenant_id,
                        scope,
                        scope_key,
                        status,
                        reason,
                        actor_id,
                        recorded_at_utc
                    )
                    SELECT
                        s.id,
                        s.id,
                        s.tenant_id,
                        'Study',
                        'study:' || lower(s.id::text),
                        'Active',
                        CASE
                            WHEN s.withdrawal_reason IS NOT NULL AND length(btrim(s.withdrawal_reason)) > 0
                                THEN left('Backfilled pre-upgrade study withdrawal legal hold: ' || s.withdrawal_reason, 2000)
                            ELSE 'Backfilled pre-upgrade study legal hold'
                        END,
                        COALESCE(NULLIF(btrim(a.actor_id), ''), 'system:migration:AddAuditCheckpointsAndLegalHolds'),
                        COALESCE(s.withdrawn_at, s.created_at, now())
                    FROM kernel.studies s
                    LEFT JOIN kernel.attestations a
                        ON a.tenant_id = s.tenant_id
                       AND a.id = s.withdrawal_attestation_id
                    WHERE s.tenant_id = v_tenant_id
                      AND s.legal_hold_active = TRUE
                    ON CONFLICT (tenant_id, hold_id, status) DO NOTHING;
                END LOOP;
                PERFORM pg_catalog.set_config('cadence.tenant_id', '', true);
            END $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropInsertOnlyGuards("kernel", "legal_holds", "disposition_decisions");
        migrationBuilder.DisableTenantIsolation("kernel", "legal_holds", "disposition_decisions");

        migrationBuilder.DropTable(
            name: "disposition_decisions",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "legal_holds",
            schema: "kernel");

        migrationBuilder.DropColumn(
            name: "algorithm",
            schema: "kernel",
            table: "audit_chain_seals");

        migrationBuilder.DropColumn(
            name: "chain_id",
            schema: "kernel",
            table: "audit_chain_seals");

        migrationBuilder.DropColumn(
            name: "cutoff_at_utc",
            schema: "kernel",
            table: "audit_chain_seals");

        migrationBuilder.DropColumn(
            name: "envelope_version",
            schema: "kernel",
            table: "audit_chain_seals");

        migrationBuilder.DropColumn(
            name: "key_id",
            schema: "kernel",
            table: "audit_chain_seals");

        migrationBuilder.DropColumn(
            name: "signature_base64",
            schema: "kernel",
            table: "audit_chain_seals");
    }
}
