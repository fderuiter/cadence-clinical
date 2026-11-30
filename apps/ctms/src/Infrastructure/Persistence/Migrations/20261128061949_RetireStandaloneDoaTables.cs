using System;

using Cadence.Database.Temporal;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

using NpgsqlTypes;

#nullable disable

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class RetireStandaloneDoaTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ctms_doa_task_endorsements",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                KernelGrantId = table.Column<Guid>(type: "uuid", nullable: true),
                StaffUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                TaskCodes = table.Column<string>(type: "jsonb", nullable: false),
                StartDate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                EndDate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                SignedOff = table.Column<bool>(type: "boolean", nullable: false),
                SignedOffAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SignedOffBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                PiSignatureHash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RevokedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                LegacySourceTable = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                LegacySourceId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ctms_doa_task_endorsements", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ctms_doa_task_endorsement_periods",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                EndorsementId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StudyId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                KernelGrantId = table.Column<Guid>(type: "uuid", nullable: true),
                StaffUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                TaskCodes = table.Column<string>(type: "jsonb", nullable: false),
                StartDate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                EndDate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                SignedOff = table.Column<bool>(type: "boolean", nullable: false),
                SignedOffAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SignedOffBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                PiSignatureHash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RevokedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                LegacySourceTable = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                LegacySourceId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                valid_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                recorded_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                _version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ctms_doa_task_endorsement_periods", x => x.Id);
                table.ForeignKey(
                    name: "FK_ctms_doa_task_endorsement_periods_ctms_doa_task_endorsement~",
                    column: x => x.EndorsementId,
                    principalTable: "ctms_doa_task_endorsements",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ctms_doa_task_endorsement_periods_EndorsementId",
            table: "ctms_doa_task_endorsement_periods",
            column: "EndorsementId");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_doa_task_endorsement_periods_SiteId_StudyId",
            table: "ctms_doa_task_endorsement_periods",
            columns: new[] { "SiteId", "StudyId" });

        migrationBuilder.CreateIndex(
            name: "IX_ctms_doa_task_endorsement_periods_tenant_id",
            table: "ctms_doa_task_endorsement_periods",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_doa_task_endorsements_KernelGrantId",
            table: "ctms_doa_task_endorsements",
            column: "KernelGrantId");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_doa_task_endorsements_SiteId",
            table: "ctms_doa_task_endorsements",
            column: "SiteId");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_doa_task_endorsements_StaffUserId",
            table: "ctms_doa_task_endorsements",
            column: "StaffUserId");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_doa_task_endorsements_StudyId",
            table: "ctms_doa_task_endorsements",
            column: "StudyId");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_doa_task_endorsements_tenant_id",
            table: "ctms_doa_task_endorsements",
            column: "tenant_id");

        // Temporarily lift FORCE ROW LEVEL SECURITY inside this transactional cutover so even a NOBYPASSRLS
        // schema-owner migration role observes and reconciles 100% of tenant rows across legacy tables.
        migrationBuilder.DisableStandaloneTenantIsolation(
            "ctms",
            ["ctms_delegation_periods", "doa_delegation_periods", "ctms_delegations", "doa_delegation_records"]);

        migrationBuilder.Sql("""
            ALTER TABLE "ctms"."ctms_site_greenlight_gates" NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE "ctms"."ctms_site_milestones" NO FORCE ROW LEVEL SECURITY;

            INSERT INTO "ctms"."ctms_doa_task_endorsements" (
                "Id",
                tenant_id,
                "StudyId",
                "SiteId",
                "KernelGrantId",
                "StaffUserId",
                "TaskCodes",
                "StartDate",
                "EndDate",
                "IsActive",
                "IsDeleted",
                "SignedOff",
                "SignedOffAt",
                "SignedOffBy",
                "PiSignatureHash",
                "RevokedAt",
                "RevokedBy",
                "LegacySourceTable",
                "LegacySourceId",
                "CreatedAt",
                "CreatedBy",
                "ReasonForChange",
                "VersionIndex"
            )
            SELECT
                d."Id",
                d.tenant_id,
                d."StudyId",
                d."SiteId",
                NULL,
                d."StaffUserId",
                d."TaskCodes",
                d."StartDate",
                d."EndDate",
                d."IsActive",
                FALSE,
                d."SignedOff",
                CASE
                    WHEN d."SignedOff" THEN COALESCE(
                        (
                            SELECT MIN(lower(p.recorded_period))
                            FROM "ctms"."ctms_delegation_periods" p
                            WHERE p."DelegationId" = d."Id"
                              AND p.tenant_id = d.tenant_id
                              AND p."SignedOff"
                        ),
                        d."CreatedAt"::timestamptz
                    )
                    ELSE NULL
                END,
                CASE
                    WHEN d."SignedOff" THEN COALESCE(
                        (
                            SELECT p."CreatedBy"
                            FROM "ctms"."ctms_delegation_periods" p
                            WHERE p."DelegationId" = d."Id"
                              AND p.tenant_id = d.tenant_id
                              AND p."SignedOff"
                            ORDER BY lower(p.recorded_period) ASC
                            LIMIT 1
                        ),
                        d."CreatedBy"
                    )
                    ELSE NULL
                END,
                NULL,
                CASE
                    WHEN NOT d."IsActive" THEN COALESCE(
                        (
                            SELECT MAX(lower(p.recorded_period))
                            FROM "ctms"."ctms_delegation_periods" p
                            WHERE p."DelegationId" = d."Id"
                              AND p.tenant_id = d.tenant_id
                              AND NOT p."IsActive"
                        ),
                        d."CreatedAt"::timestamptz
                    )
                    ELSE NULL
                END,
                CASE
                    WHEN NOT d."IsActive" THEN COALESCE(
                        (
                            SELECT p."CreatedBy"
                            FROM "ctms"."ctms_delegation_periods" p
                            WHERE p."DelegationId" = d."Id"
                              AND p.tenant_id = d.tenant_id
                              AND NOT p."IsActive"
                            ORDER BY lower(p.recorded_period) DESC
                            LIMIT 1
                        ),
                        d."CreatedBy"
                    )
                    ELSE NULL
                END,
                'ctms_delegations',
                d."Id",
                d."CreatedAt",
                d."CreatedBy",
                d."ReasonForChange",
                d."VersionIndex"
            FROM "ctms"."ctms_delegations" d;

            INSERT INTO "ctms"."ctms_doa_task_endorsements" (
                "Id",
                tenant_id,
                "StudyId",
                "SiteId",
                "KernelGrantId",
                "StaffUserId",
                "TaskCodes",
                "StartDate",
                "EndDate",
                "IsActive",
                "IsDeleted",
                "SignedOff",
                "SignedOffAt",
                "SignedOffBy",
                "PiSignatureHash",
                "RevokedAt",
                "RevokedBy",
                "LegacySourceTable",
                "LegacySourceId",
                "CreatedAt",
                "CreatedBy",
                "ReasonForChange",
                "VersionIndex"
            )
            SELECT
                CASE
                    WHEN EXISTS (SELECT 1 FROM "ctms"."ctms_delegations" cd WHERE cd."Id" = r."Id")
                         OR char_length(r."Id") > 250
                    THEN 'doa:' || left(r."Id", 210) || ':' || substr(md5(r."Id"), 1, 8)
                    ELSE r."Id"
                END,
                r.tenant_id,
                COALESCE(
                    (
                        SELECT CASE WHEN COUNT(DISTINCT s."StudyId") = 1 THEN MIN(s."StudyId") ELSE '' END
                        FROM (
                            SELECT g."StudyId"
                            FROM "ctms"."ctms_site_greenlight_gates" g
                            WHERE g.tenant_id = r.tenant_id AND g."SiteId" = r."SiteId" AND g."StudyId" <> ''
                            UNION
                            SELECT m."StudyId"
                            FROM "ctms"."ctms_site_milestones" m
                            WHERE m.tenant_id = r.tenant_id AND m."SiteId" = r."SiteId" AND m."StudyId" <> ''
                            UNION
                            SELECT cd."StudyId"
                            FROM "ctms"."ctms_delegations" cd
                            WHERE cd.tenant_id = r.tenant_id AND cd."SiteId" = r."SiteId" AND cd."StudyId" <> ''
                        ) s
                    ),
                    ''
                ),
                left(r."SiteId", 255),
                NULL,
                left(r."StaffUserId", 255),
                jsonb_build_array(r."TaskCode"),
                to_char(r."StartDate" AT TIME ZONE 'UTC', 'YYYY-MM-DD'),
                CASE WHEN r."EndDate" IS NULL THEN NULL ELSE to_char(r."EndDate" AT TIME ZONE 'UTC', 'YYYY-MM-DD') END,
                r."IsActive",
                r."IsDeleted",
                (r."PiApprovedAt" IS NOT NULL OR r."PiSignatureHash" IS NOT NULL OR upper(r."Status") IN ('ACTIVE', 'SIGNED_OFF', 'APPROVED')),
                r."PiApprovedAt",
                NULL,
                left(r."PiSignatureHash", 255),
                CASE
                    WHEN NOT r."IsActive" OR upper(r."Status") = 'REVOKED'
                    THEN COALESCE(r."EndDate", r."CreatedAt"::timestamptz)
                    ELSE NULL
                END,
                NULL,
                'doa_delegation_records',
                left(r."Id", 255),
                r."CreatedAt",
                left(r."CreatedBy", 255),
                left(r."ReasonForChange", 1000),
                r."VersionIndex"
            FROM "ctms"."doa_delegation_records" r;

            ALTER TABLE "ctms"."ctms_site_greenlight_gates" FORCE ROW LEVEL SECURITY;
            ALTER TABLE "ctms"."ctms_site_milestones" FORCE ROW LEVEL SECURITY;

            INSERT INTO "ctms"."ctms_doa_task_endorsement_periods" (
                "Id",
                tenant_id,
                "EndorsementId",
                "StudyId",
                "SiteId",
                "KernelGrantId",
                "StaffUserId",
                "TaskCodes",
                "StartDate",
                "EndDate",
                "IsActive",
                "SignedOff",
                "SignedOffAt",
                "SignedOffBy",
                "PiSignatureHash",
                "RevokedAt",
                "RevokedBy",
                "LegacySourceTable",
                "LegacySourceId",
                "CreatedBy",
                "ReasonForChange",
                valid_period,
                recorded_period,
                _version
            )
            SELECT
                'ctms:' || p."Id",
                p.tenant_id,
                e."Id",
                p."StudyCode",
                p."SiteCode",
                NULL,
                p."StaffUserId",
                p."TaskCodes",
                p."StartDate",
                p."EndDate",
                p."IsActive",
                p."SignedOff",
                CASE WHEN p."SignedOff" THEN lower(p.recorded_period) ELSE NULL END,
                CASE WHEN p."SignedOff" THEN p."CreatedBy" ELSE NULL END,
                NULL,
                CASE WHEN NOT p."IsActive" THEN lower(p.recorded_period) ELSE NULL END,
                CASE WHEN NOT p."IsActive" THEN p."CreatedBy" ELSE NULL END,
                'ctms_delegation_periods',
                p."Id",
                p."CreatedBy",
                p."ReasonForChange",
                p.valid_period,
                p.recorded_period,
                p._version
            FROM "ctms"."ctms_delegation_periods" p
            JOIN "ctms"."ctms_doa_task_endorsements" e
              ON e."LegacySourceTable" = 'ctms_delegations'
             AND e."LegacySourceId" = p."DelegationId"
             AND e.tenant_id = p.tenant_id;

            INSERT INTO "ctms"."ctms_doa_task_endorsement_periods" (
                "Id",
                tenant_id,
                "EndorsementId",
                "StudyId",
                "SiteId",
                "KernelGrantId",
                "StaffUserId",
                "TaskCodes",
                "StartDate",
                "EndDate",
                "IsActive",
                "SignedOff",
                "SignedOffAt",
                "SignedOffBy",
                "PiSignatureHash",
                "RevokedAt",
                "RevokedBy",
                "LegacySourceTable",
                "LegacySourceId",
                "CreatedBy",
                "ReasonForChange",
                valid_period,
                recorded_period,
                _version
            )
            SELECT
                'doa:' || p."Id",
                p.tenant_id,
                e."Id",
                e."StudyId",
                p."SiteCode",
                NULL,
                p."StaffUserId",
                jsonb_build_array(p."TaskCode"),
                to_char(p."StartDate" AT TIME ZONE 'UTC', 'YYYY-MM-DD'),
                CASE WHEN p."EndDate" IS NULL THEN NULL ELSE to_char(p."EndDate" AT TIME ZONE 'UTC', 'YYYY-MM-DD') END,
                p."IsActive",
                (p."PiApprovedAt" IS NOT NULL OR p."PiSignatureHash" IS NOT NULL OR upper(p."Status") IN ('ACTIVE', 'SIGNED_OFF', 'APPROVED')),
                p."PiApprovedAt",
                NULL,
                p."PiSignatureHash",
                CASE
                    WHEN NOT p."IsActive" OR upper(p."Status") = 'REVOKED'
                    THEN COALESCE(p."EndDate", lower(p.recorded_period))
                    ELSE NULL
                END,
                NULL,
                'doa_delegation_periods',
                p."Id",
                p."CreatedBy",
                p."ReasonForChange",
                p.valid_period,
                p.recorded_period,
                p._version
            FROM "ctms"."doa_delegation_periods" p
            JOIN "ctms"."ctms_doa_task_endorsements" e
              ON e."LegacySourceTable" = 'doa_delegation_records'
             AND e."LegacySourceId" = p."DelegationRecordId"
             AND e.tenant_id = p.tenant_id;

            INSERT INTO "ctms"."ctms_doa_task_endorsement_periods" (
                "Id",
                tenant_id,
                "EndorsementId",
                "StudyId",
                "SiteId",
                "KernelGrantId",
                "StaffUserId",
                "TaskCodes",
                "StartDate",
                "EndDate",
                "IsActive",
                "SignedOff",
                "SignedOffAt",
                "SignedOffBy",
                "PiSignatureHash",
                "RevokedAt",
                "RevokedBy",
                "LegacySourceTable",
                "LegacySourceId",
                "CreatedBy",
                "ReasonForChange",
                valid_period,
                recorded_period,
                _version
            )
            SELECT
                'syn:' || md5(e."Id"),
                e.tenant_id,
                e."Id",
                e."StudyId",
                e."SiteId",
                e."KernelGrantId",
                e."StaffUserId",
                e."TaskCodes",
                e."StartDate",
                e."EndDate",
                e."IsActive",
                e."SignedOff",
                e."SignedOffAt",
                e."SignedOffBy",
                e."PiSignatureHash",
                e."RevokedAt",
                e."RevokedBy",
                'synthesized',
                e."LegacySourceId",
                e."CreatedBy",
                e."ReasonForChange",
                tstzrange(e."CreatedAt"::timestamptz, NULL, '[)'),
                tstzrange(e."CreatedAt"::timestamptz, NULL, '[)'),
                0
            FROM "ctms"."ctms_doa_task_endorsements" e
            WHERE NOT EXISTS (
                SELECT 1
                FROM "ctms"."ctms_doa_task_endorsement_periods" p
                WHERE p."EndorsementId" = e."Id"
            );
            """);

        migrationBuilder.EnableStandaloneBitemporalGuards("ctms", "ctms_doa_task_endorsement_periods", "EndorsementId");

        // Fail-closed cutover reconciliation guard (SQLSTATE KD001): abort and roll back if any legacy assignment,
        // sign-off state, signature hash, or historical bitemporal period row failed to reconcile.
        migrationBuilder.Sql("""
            DO $verify$
            DECLARE
                v_ctms_src bigint;
                v_ctms_dst bigint;
                v_doa_src bigint;
                v_doa_dst bigint;
                v_ctms_per_src bigint;
                v_ctms_per_dst bigint;
                v_doa_per_src bigint;
                v_doa_per_dst bigint;
            BEGIN
                SELECT COUNT(*) INTO v_ctms_src FROM "ctms"."ctms_delegations";
                SELECT COUNT(*) INTO v_ctms_dst FROM "ctms"."ctms_doa_task_endorsements" WHERE "LegacySourceTable" = 'ctms_delegations';
                IF v_ctms_src <> v_ctms_dst THEN
                    RAISE EXCEPTION 'CTMS DOA cutover reconciliation failed: ctms_delegations count (%) != migrated count (%)',
                        v_ctms_src, v_ctms_dst USING ERRCODE = 'KD001';
                END IF;

                SELECT COUNT(*) INTO v_doa_src FROM "ctms"."doa_delegation_records";
                SELECT COUNT(*) INTO v_doa_dst FROM "ctms"."ctms_doa_task_endorsements" WHERE "LegacySourceTable" = 'doa_delegation_records';
                IF v_doa_src <> v_doa_dst THEN
                    RAISE EXCEPTION 'CTMS DOA cutover reconciliation failed: doa_delegation_records count (%) != migrated count (%)',
                        v_doa_src, v_doa_dst USING ERRCODE = 'KD001';
                END IF;

                IF EXISTS (
                    SELECT 1
                    FROM "ctms"."ctms_delegations" d
                    LEFT JOIN "ctms"."ctms_doa_task_endorsements" e
                      ON e."LegacySourceTable" = 'ctms_delegations'
                     AND e."LegacySourceId" = d."Id"
                     AND e.tenant_id = d.tenant_id
                    WHERE e."Id" IS NULL
                       OR e."IsActive" IS DISTINCT FROM d."IsActive"
                       OR e."SignedOff" IS DISTINCT FROM d."SignedOff"
                       OR e."StaffUserId" IS DISTINCT FROM d."StaffUserId"
                       OR e."TaskCodes" IS DISTINCT FROM d."TaskCodes"
                ) THEN
                    RAISE EXCEPTION 'CTMS DOA cutover reconciliation failed: ctms_delegations field/sign-off mismatch'
                        USING ERRCODE = 'KD001';
                END IF;

                IF EXISTS (
                    SELECT 1
                    FROM "ctms"."doa_delegation_records" r
                    LEFT JOIN "ctms"."ctms_doa_task_endorsements" e
                      ON e."LegacySourceTable" = 'doa_delegation_records'
                     AND e."LegacySourceId" = left(r."Id", 255)
                     AND e.tenant_id = r.tenant_id
                    WHERE e."Id" IS NULL
                       OR e."IsActive" IS DISTINCT FROM r."IsActive"
                       OR e."IsDeleted" IS DISTINCT FROM r."IsDeleted"
                       OR e."SignedOff" IS DISTINCT FROM (r."PiApprovedAt" IS NOT NULL OR r."PiSignatureHash" IS NOT NULL OR upper(r."Status") IN ('ACTIVE', 'SIGNED_OFF', 'APPROVED'))
                       OR e."SignedOffAt" IS DISTINCT FROM r."PiApprovedAt"
                       OR e."PiSignatureHash" IS DISTINCT FROM left(r."PiSignatureHash", 255)
                ) THEN
                    RAISE EXCEPTION 'CTMS DOA cutover reconciliation failed: doa_delegation_records sign-off/signature mismatch'
                        USING ERRCODE = 'KD001';
                END IF;

                SELECT COUNT(*) INTO v_ctms_per_src FROM "ctms"."ctms_delegation_periods";
                SELECT COUNT(*) INTO v_ctms_per_dst FROM "ctms"."ctms_doa_task_endorsement_periods" WHERE "LegacySourceTable" = 'ctms_delegation_periods';
                IF v_ctms_per_src <> v_ctms_per_dst THEN
                    RAISE EXCEPTION 'CTMS DOA cutover reconciliation failed: ctms_delegation_periods count (%) != migrated count (%)',
                        v_ctms_per_src, v_ctms_per_dst USING ERRCODE = 'KD001';
                END IF;

                SELECT COUNT(*) INTO v_doa_per_src FROM "ctms"."doa_delegation_periods";
                SELECT COUNT(*) INTO v_doa_per_dst FROM "ctms"."ctms_doa_task_endorsement_periods" WHERE "LegacySourceTable" = 'doa_delegation_periods';
                IF v_doa_per_src <> v_doa_per_dst THEN
                    RAISE EXCEPTION 'CTMS DOA cutover reconciliation failed: doa_delegation_periods count (%) != migrated count (%)',
                        v_doa_per_src, v_doa_per_dst USING ERRCODE = 'KD001';
                END IF;

                IF EXISTS (
                    SELECT 1
                    FROM "ctms"."ctms_delegation_periods" p
                    LEFT JOIN "ctms"."ctms_doa_task_endorsement_periods" ep
                      ON ep."LegacySourceTable" = 'ctms_delegation_periods'
                     AND ep."LegacySourceId" = p."Id"
                     AND ep.tenant_id = p.tenant_id
                    WHERE ep."Id" IS NULL
                       OR ep."IsActive" IS DISTINCT FROM p."IsActive"
                       OR ep."SignedOff" IS DISTINCT FROM p."SignedOff"
                       OR ep.valid_period IS DISTINCT FROM p.valid_period
                       OR ep.recorded_period IS DISTINCT FROM p.recorded_period
                ) THEN
                    RAISE EXCEPTION 'CTMS DOA cutover reconciliation failed: ctms_delegation_periods temporal/sign-off mismatch'
                        USING ERRCODE = 'KD001';
                END IF;

                IF EXISTS (
                    SELECT 1
                    FROM "ctms"."doa_delegation_periods" p
                    LEFT JOIN "ctms"."ctms_doa_task_endorsement_periods" ep
                      ON ep."LegacySourceTable" = 'doa_delegation_periods'
                     AND ep."LegacySourceId" = p."Id"
                     AND ep.tenant_id = p.tenant_id
                    WHERE ep."Id" IS NULL
                       OR ep."IsActive" IS DISTINCT FROM p."IsActive"
                       OR ep."SignedOffAt" IS DISTINCT FROM p."PiApprovedAt"
                       OR ep."PiSignatureHash" IS DISTINCT FROM p."PiSignatureHash"
                       OR ep.valid_period IS DISTINCT FROM p.valid_period
                       OR ep.recorded_period IS DISTINCT FROM p.recorded_period
                ) THEN
                    RAISE EXCEPTION 'CTMS DOA cutover reconciliation failed: doa_delegation_periods temporal/signature mismatch'
                        USING ERRCODE = 'KD001';
                END IF;

                IF EXISTS (
                    SELECT 1
                    FROM "ctms"."ctms_doa_task_endorsements" e
                    WHERE NOT EXISTS (
                        SELECT 1
                        FROM "ctms"."ctms_doa_task_endorsement_periods" ep
                        WHERE ep."EndorsementId" = e."Id"
                    )
                ) THEN
                    RAISE EXCEPTION 'CTMS DOA cutover reconciliation failed: endorsement missing bitemporal period history'
                        USING ERRCODE = 'KD001';
                END IF;
            END
            $verify$;
            """);

        migrationBuilder.EnableStandaloneTenantIsolation(
            "ctms",
            ["ctms_doa_task_endorsements", "ctms_doa_task_endorsement_periods"]);

        migrationBuilder.DisableStandaloneBitemporalGuards("ctms", "ctms_delegation_periods");
        migrationBuilder.DisableStandaloneBitemporalGuards("ctms", "doa_delegation_periods");

        migrationBuilder.DropTable(
            name: "ctms_delegation_periods");

        migrationBuilder.DropTable(
            name: "doa_delegation_periods");

        migrationBuilder.DropTable(
            name: "ctms_delegations");

        migrationBuilder.DropTable(
            name: "doa_delegation_records");

        migrationBuilder.Sql(StandaloneTemporalSql.CreateAppendOnlyFunctionSql("ctms"));
        migrationBuilder.Sql(StandaloneTenantIsolationSql.GrantAppRoleSql("ctms"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DisableStandaloneTenantIsolation(
            "ctms",
            ["ctms_doa_task_endorsements", "ctms_doa_task_endorsement_periods"]);
        migrationBuilder.DisableStandaloneBitemporalGuards("ctms", "ctms_doa_task_endorsement_periods");

        migrationBuilder.CreateTable(
            name: "ctms_delegations",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                EndDate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                SignedOff = table.Column<bool>(type: "boolean", nullable: false),
                SiteId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StartDate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                StudyId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                TaskCodes = table.Column<string>(type: "jsonb", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ctms_delegations", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "doa_delegation_records",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false),
                EndDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                PiApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PiSignatureHash = table.Column<string>(type: "text", nullable: true),
                ReasonForChange = table.Column<string>(type: "text", nullable: false),
                SiteId = table.Column<string>(type: "text", nullable: false),
                StaffUserId = table.Column<string>(type: "text", nullable: false),
                StartDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<string>(type: "text", nullable: false),
                TaskCode = table.Column<string>(type: "text", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_doa_delegation_records", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ctms_delegation_periods",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                DelegationId = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                EndDate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                recorded_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                SignedOff = table.Column<bool>(type: "boolean", nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StartDate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                TaskCodes = table.Column<string>(type: "jsonb", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                valid_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                _version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ctms_delegation_periods", x => x.Id);
                table.ForeignKey(
                    name: "FK_ctms_delegation_periods_ctms_delegations_DelegationId",
                    column: x => x.DelegationId,
                    principalTable: "ctms_delegations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "doa_delegation_periods",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                DelegationRecordId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                EndDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                PiApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PiSignatureHash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                recorded_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StartDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                TaskCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                valid_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                _version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_doa_delegation_periods", x => x.Id);
                table.ForeignKey(
                    name: "FK_doa_delegation_periods_doa_delegation_records_DelegationRec~",
                    column: x => x.DelegationRecordId,
                    principalTable: "doa_delegation_records",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ctms_delegation_periods_DelegationId",
            table: "ctms_delegation_periods",
            column: "DelegationId");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_delegation_periods_SiteCode_StudyCode",
            table: "ctms_delegation_periods",
            columns: new[] { "SiteCode", "StudyCode" });

        migrationBuilder.CreateIndex(
            name: "IX_ctms_delegation_periods_tenant_id",
            table: "ctms_delegation_periods",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_delegations_SiteId",
            table: "ctms_delegations",
            column: "SiteId");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_delegations_StaffUserId",
            table: "ctms_delegations",
            column: "StaffUserId");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_delegations_StudyId",
            table: "ctms_delegations",
            column: "StudyId");

        migrationBuilder.CreateIndex(
            name: "IX_ctms_delegations_tenant_id",
            table: "ctms_delegations",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_doa_delegation_periods_DelegationRecordId",
            table: "doa_delegation_periods",
            column: "DelegationRecordId");

        migrationBuilder.CreateIndex(
            name: "IX_doa_delegation_periods_SiteCode",
            table: "doa_delegation_periods",
            column: "SiteCode");

        migrationBuilder.CreateIndex(
            name: "IX_doa_delegation_periods_tenant_id",
            table: "doa_delegation_periods",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_doa_delegation_records_SiteId",
            table: "doa_delegation_records",
            column: "SiteId");

        migrationBuilder.CreateIndex(
            name: "IX_doa_delegation_records_StaffUserId",
            table: "doa_delegation_records",
            column: "StaffUserId");

        migrationBuilder.CreateIndex(
            name: "IX_doa_delegation_records_TaskCode",
            table: "doa_delegation_records",
            column: "TaskCode");

        migrationBuilder.CreateIndex(
            name: "IX_doa_delegation_records_tenant_id",
            table: "doa_delegation_records",
            column: "tenant_id");

        migrationBuilder.Sql("""
            INSERT INTO "ctms"."ctms_delegations" (
                "Id", "CreatedAt", "CreatedBy", "EndDate", "IsActive", "ReasonForChange",
                "SignedOff", "SiteId", "StaffUserId", "StartDate", "StudyId", "TaskCodes",
                tenant_id, "VersionIndex"
            )
            SELECT
                left(COALESCE(e."LegacySourceId", e."Id"), 36),
                e."CreatedAt",
                e."CreatedBy",
                e."EndDate",
                e."IsActive",
                e."ReasonForChange",
                e."SignedOff",
                e."SiteId",
                e."StaffUserId",
                e."StartDate",
                e."StudyId",
                e."TaskCodes",
                e.tenant_id,
                e."VersionIndex"
            FROM "ctms"."ctms_doa_task_endorsements" e
            WHERE COALESCE(e."LegacySourceTable", 'ctms_delegations') <> 'doa_delegation_records';

            INSERT INTO "ctms"."doa_delegation_records" (
                "Id", "CreatedAt", "CreatedBy", "EndDate", "IsActive", "IsDeleted",
                "PiApprovedAt", "PiSignatureHash", "ReasonForChange", "SiteId",
                "StaffUserId", "StartDate", "Status", "TaskCode", tenant_id, "VersionIndex"
            )
            SELECT
                COALESCE(e."LegacySourceId", e."Id"),
                e."CreatedAt",
                e."CreatedBy",
                CASE WHEN e."EndDate" IS NULL OR e."EndDate" = '' THEN NULL ELSE (e."EndDate" || 'T00:00:00Z')::timestamptz END,
                e."IsActive",
                e."IsDeleted",
                e."SignedOffAt",
                e."PiSignatureHash",
                e."ReasonForChange",
                e."SiteId",
                e."StaffUserId",
                (e."StartDate" || 'T00:00:00Z')::timestamptz,
                CASE WHEN NOT e."IsActive" THEN 'REVOKED' WHEN e."SignedOff" THEN 'ACTIVE' ELSE 'PENDING_SIGNOFF' END,
                COALESCE(e."TaskCodes"->>0, ''),
                e.tenant_id,
                e."VersionIndex"
            FROM "ctms"."ctms_doa_task_endorsements" e
            WHERE e."LegacySourceTable" = 'doa_delegation_records';

            INSERT INTO "ctms"."ctms_delegation_periods" (
                "Id", "CreatedBy", "DelegationId", "EndDate", "IsActive", "ReasonForChange",
                recorded_period, "SignedOff", "SiteCode", "StaffUserId", "StartDate",
                "StudyCode", "TaskCodes", tenant_id, valid_period, _version
            )
            SELECT
                left(COALESCE(ep."LegacySourceId", md5(ep."Id")), 36),
                ep."CreatedBy",
                left(COALESCE(e."LegacySourceId", e."Id"), 36),
                ep."EndDate",
                ep."IsActive",
                ep."ReasonForChange",
                ep.recorded_period,
                ep."SignedOff",
                ep."SiteId",
                ep."StaffUserId",
                ep."StartDate",
                ep."StudyId",
                ep."TaskCodes",
                ep.tenant_id,
                ep.valid_period,
                ep._version
            FROM "ctms"."ctms_doa_task_endorsement_periods" ep
            JOIN "ctms"."ctms_doa_task_endorsements" e ON e."Id" = ep."EndorsementId"
            WHERE COALESCE(e."LegacySourceTable", 'ctms_delegations') <> 'doa_delegation_records';

            INSERT INTO "ctms"."doa_delegation_periods" (
                "Id", "CreatedBy", "DelegationRecordId", "EndDate", "IsActive", "PiApprovedAt",
                "PiSignatureHash", "ReasonForChange", recorded_period, "SiteCode",
                "StaffUserId", "StartDate", "Status", "TaskCode", tenant_id, valid_period, _version
            )
            SELECT
                left(COALESCE(ep."LegacySourceId", md5(ep."Id")), 36),
                ep."CreatedBy",
                COALESCE(e."LegacySourceId", e."Id"),
                CASE WHEN ep."EndDate" IS NULL OR ep."EndDate" = '' THEN NULL ELSE (ep."EndDate" || 'T00:00:00Z')::timestamptz END,
                ep."IsActive",
                ep."SignedOffAt",
                ep."PiSignatureHash",
                ep."ReasonForChange",
                ep.recorded_period,
                ep."SiteId",
                ep."StaffUserId",
                (ep."StartDate" || 'T00:00:00Z')::timestamptz,
                CASE WHEN NOT ep."IsActive" THEN 'REVOKED' WHEN ep."SignedOff" THEN 'ACTIVE' ELSE 'PENDING_SIGNOFF' END,
                COALESCE(ep."TaskCodes"->>0, ''),
                ep.tenant_id,
                ep.valid_period,
                ep._version
            FROM "ctms"."ctms_doa_task_endorsement_periods" ep
            JOIN "ctms"."ctms_doa_task_endorsements" e ON e."Id" = ep."EndorsementId"
            WHERE e."LegacySourceTable" = 'doa_delegation_records';
            """);

        migrationBuilder.EnableStandaloneTenantIsolation(
            "ctms",
            ["ctms_delegations", "doa_delegation_records", "ctms_delegation_periods", "doa_delegation_periods"]);
        migrationBuilder.EnableStandaloneBitemporalGuards("ctms", "ctms_delegation_periods", "DelegationId");
        migrationBuilder.EnableStandaloneBitemporalGuards("ctms", "doa_delegation_periods", "DelegationRecordId");

        migrationBuilder.DropTable(
            name: "ctms_doa_task_endorsement_periods");

        migrationBuilder.DropTable(
            name: "ctms_doa_task_endorsements");

        migrationBuilder.Sql(StandaloneTenantIsolationSql.GrantAppRoleSql("ctms"));
    }
}
