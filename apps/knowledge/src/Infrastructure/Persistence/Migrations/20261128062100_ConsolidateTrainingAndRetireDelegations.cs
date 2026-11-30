using System;

using Cadence.Database.Temporal;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

using NpgsqlTypes;

#nullable disable

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class ConsolidateTrainingAndRetireDelegations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ModulesJson",
            table: "TrainingCurricula",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "PassingScore",
            table: "TrainingCurricula",
            type: "double precision",
            nullable: false,
            defaultValue: 0.80000000000000004);

        migrationBuilder.AddColumn<int>(
            name: "ProtocolVersionNumber",
            table: "TrainingCurricula",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddColumn<string>(
            name: "QualificationCode",
            table: "TrainingCurricula",
            type: "character varying(128)",
            maxLength: 128,
            nullable: false,
            defaultValue: "protocol_training");

        migrationBuilder.AddColumn<string>(
            name: "QuizQuestionsJson",
            table: "TrainingCurricula",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "EtmfDocumentId",
            table: "TrainingCertificates",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "KernelArtifactVersionRef",
            table: "TrainingCertificates",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "KernelQualificationRef",
            table: "TrainingCertificates",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "EtmfDocumentId",
            table: "TrainingAssignments",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "KernelArtifactVersionRef",
            table: "TrainingAssignments",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "KernelQualificationRef",
            table: "TrainingAssignments",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "archived_duty_endorsements",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                StudyId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffRole = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                TaskCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Duties = table.Column<string>(type: "text", nullable: false),
                Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                SignedOff = table.Column<bool>(type: "boolean", nullable: false),
                PiSignatureHash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                PiApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                BatchTransactionId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ArchivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                _version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_archived_duty_endorsements", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "archived_duty_endorsement_periods",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                EndorsementId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StudyId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffRole = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                TaskCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Duties = table.Column<string>(type: "text", nullable: false),
                Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                SignedOff = table.Column<bool>(type: "boolean", nullable: false),
                PiSignatureHash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                PiApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                BatchTransactionId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                valid_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                recorded_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                _version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_archived_duty_endorsement_periods", x => x.Id);
                table.ForeignKey(
                    name: "FK_archived_duty_endorsement_periods_archived_duty_endorsement~",
                    column: x => x.EndorsementId,
                    principalTable: "archived_duty_endorsements",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_archived_duty_endorsement_periods_EndorsementId",
            table: "archived_duty_endorsement_periods",
            column: "EndorsementId");

        migrationBuilder.CreateIndex(
            name: "IX_archived_duty_endorsement_periods_StudyId_SiteId",
            table: "archived_duty_endorsement_periods",
            columns: new[] { "StudyId", "SiteId" });

        migrationBuilder.CreateIndex(
            name: "IX_archived_duty_endorsement_periods_tenant_id",
            table: "archived_duty_endorsement_periods",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_archived_duty_endorsements_StaffUserId",
            table: "archived_duty_endorsements",
            column: "StaffUserId");

        migrationBuilder.CreateIndex(
            name: "IX_archived_duty_endorsements_StudyId_SiteId",
            table: "archived_duty_endorsements",
            columns: new[] { "StudyId", "SiteId" });

        migrationBuilder.CreateIndex(
            name: "IX_archived_duty_endorsements_tenant_id",
            table: "archived_duty_endorsements",
            column: "tenant_id");

        // Temporarily lift FORCE ROW LEVEL SECURITY inside this transactional cutover so even a NOBYPASSRLS
        // schema-owner migration role observes and reconciles 100% of tenant rows in legacy tables.
        migrationBuilder.DisableStandaloneTenantIsolation(
            "knowledge",
            ["delegation_record_periods", "DelegationRecords"]);

        migrationBuilder.Sql("""
            INSERT INTO "knowledge"."archived_duty_endorsements" (
                "Id",
                tenant_id,
                "StudyId",
                "SiteId",
                "StaffUserId",
                "StaffName",
                "StaffRole",
                "TaskCode",
                "Duties",
                "Status",
                "SignedOff",
                "PiSignatureHash",
                "PiApprovedAt",
                "BatchTransactionId",
                "CreatedAt",
                "CreatedBy",
                "ArchivedAt",
                _version
            )
            SELECT
                left(r."Id", 255),
                r.tenant_id,
                left(r."StudyId", 255),
                left(r."SiteId", 255),
                left(r."StaffUserId", 255),
                left(r."StaffName", 255),
                left(r."Role", 255),
                left(r."TaskCode", 100),
                r."Duties",
                left(r."Status", 50),
                r."SignedOff",
                left(r."PiSignatureHash", 255),
                r."PiApprovedAt",
                left(r."BatchTransactionId", 100),
                r."CreatedAt",
                left(r."CreatedBy", 255),
                statement_timestamp(),
                r._version
            FROM "knowledge"."DelegationRecords" r;

            INSERT INTO "knowledge"."archived_duty_endorsement_periods" (
                "Id",
                tenant_id,
                "EndorsementId",
                "StudyId",
                "SiteId",
                "StaffUserId",
                "StaffName",
                "StaffRole",
                "TaskCode",
                "Duties",
                "Status",
                "SignedOff",
                "PiSignatureHash",
                "PiApprovedAt",
                "BatchTransactionId",
                "CreatedBy",
                "ReasonForChange",
                valid_period,
                recorded_period,
                _version
            )
            SELECT
                'leg:' || p."Id",
                p.tenant_id,
                left(p."DelegationRecordId", 255),
                p."StudyCode",
                p."SiteCode",
                p."StaffUserId",
                p."StaffName",
                p."Role",
                p."TaskCode",
                p."Duties",
                p."Status",
                p."SignedOff",
                p."PiSignatureHash",
                p."PiApprovedAt",
                p."BatchTransactionId",
                p."CreatedBy",
                p."ReasonForChange",
                p.valid_period,
                p.recorded_period,
                p._version
            FROM "knowledge"."delegation_record_periods" p;

            INSERT INTO "knowledge"."archived_duty_endorsement_periods" (
                "Id",
                tenant_id,
                "EndorsementId",
                "StudyId",
                "SiteId",
                "StaffUserId",
                "StaffName",
                "StaffRole",
                "TaskCode",
                "Duties",
                "Status",
                "SignedOff",
                "PiSignatureHash",
                "PiApprovedAt",
                "BatchTransactionId",
                "CreatedBy",
                "ReasonForChange",
                valid_period,
                recorded_period,
                _version
            )
            SELECT
                'syn:' || md5(a."Id"),
                a.tenant_id,
                a."Id",
                a."StudyId",
                a."SiteId",
                a."StaffUserId",
                a."StaffName",
                a."StaffRole",
                a."TaskCode",
                a."Duties",
                a."Status",
                a."SignedOff",
                a."PiSignatureHash",
                a."PiApprovedAt",
                a."BatchTransactionId",
                a."CreatedBy",
                'Synthesized historical period during Knowledge delegation archive cutover',
                tstzrange(a."CreatedAt", NULL, '[)'),
                tstzrange(a."CreatedAt", NULL, '[)'),
                a._version
            FROM "knowledge"."archived_duty_endorsements" a
            WHERE NOT EXISTS (
                SELECT 1
                FROM "knowledge"."archived_duty_endorsement_periods" p
                WHERE p."EndorsementId" = a."Id"
            );
            """);

        migrationBuilder.EnableStandaloneInsertOnlyGuards("knowledge", ["archived_duty_endorsements"]);
        migrationBuilder.EnableStandaloneBitemporalGuards("knowledge", "archived_duty_endorsement_periods", "EndorsementId");

        // Fail-closed archive reconciliation guard (SQLSTATE KD001): abort and roll back if any legacy duty
        // endorsement, sign-off signature, or historical bitemporal period row failed to archive.
        migrationBuilder.Sql("""
            DO $verify$
            DECLARE
                v_rec_src bigint;
                v_rec_dst bigint;
                v_per_src bigint;
                v_per_dst bigint;
            BEGIN
                SELECT COUNT(*) INTO v_rec_src FROM "knowledge"."DelegationRecords";
                SELECT COUNT(*) INTO v_rec_dst FROM "knowledge"."archived_duty_endorsements";
                IF v_rec_src <> v_rec_dst THEN
                    RAISE EXCEPTION 'Knowledge delegation archive reconciliation failed: DelegationRecords count (%) != archived count (%)',
                        v_rec_src, v_rec_dst USING ERRCODE = 'KD001';
                END IF;

                IF EXISTS (
                    SELECT 1
                    FROM "knowledge"."DelegationRecords" r
                    LEFT JOIN "knowledge"."archived_duty_endorsements" a
                      ON a."Id" = left(r."Id", 255)
                     AND a.tenant_id = r.tenant_id
                    WHERE a."Id" IS NULL
                       OR a."SignedOff" IS DISTINCT FROM r."SignedOff"
                       OR a."PiSignatureHash" IS DISTINCT FROM left(r."PiSignatureHash", 255)
                       OR a."PiApprovedAt" IS DISTINCT FROM r."PiApprovedAt"
                       OR a."Status" IS DISTINCT FROM left(r."Status", 50)
                       OR a."StaffUserId" IS DISTINCT FROM left(r."StaffUserId", 255)
                       OR a."TaskCode" IS DISTINCT FROM left(r."TaskCode", 100)
                ) THEN
                    RAISE EXCEPTION 'Knowledge delegation archive reconciliation failed: DelegationRecords sign-off/field mismatch'
                        USING ERRCODE = 'KD001';
                END IF;

                SELECT COUNT(*) INTO v_per_src FROM "knowledge"."delegation_record_periods";
                SELECT COUNT(*) INTO v_per_dst
                FROM "knowledge"."archived_duty_endorsement_periods"
                WHERE "Id" LIKE 'leg:%';
                IF v_per_src <> v_per_dst THEN
                    RAISE EXCEPTION 'Knowledge delegation archive reconciliation failed: delegation_record_periods count (%) != archived count (%)',
                        v_per_src, v_per_dst USING ERRCODE = 'KD001';
                END IF;

                IF EXISTS (
                    SELECT 1
                    FROM "knowledge"."delegation_record_periods" p
                    LEFT JOIN "knowledge"."archived_duty_endorsement_periods" ap
                      ON ap."Id" = 'leg:' || p."Id"
                     AND ap.tenant_id = p.tenant_id
                    WHERE ap."Id" IS NULL
                       OR ap."SignedOff" IS DISTINCT FROM p."SignedOff"
                       OR ap."PiSignatureHash" IS DISTINCT FROM p."PiSignatureHash"
                       OR ap."PiApprovedAt" IS DISTINCT FROM p."PiApprovedAt"
                       OR ap."Status" IS DISTINCT FROM p."Status"
                       OR ap.valid_period IS DISTINCT FROM p.valid_period
                       OR ap.recorded_period IS DISTINCT FROM p.recorded_period
                ) THEN
                    RAISE EXCEPTION 'Knowledge delegation archive reconciliation failed: delegation_record_periods temporal/signature mismatch'
                        USING ERRCODE = 'KD001';
                END IF;

                IF EXISTS (
                    SELECT 1
                    FROM "knowledge"."archived_duty_endorsements" a
                    WHERE NOT EXISTS (
                        SELECT 1
                        FROM "knowledge"."archived_duty_endorsement_periods" ap
                        WHERE ap."EndorsementId" = a."Id"
                    )
                ) THEN
                    RAISE EXCEPTION 'Knowledge delegation archive reconciliation failed: archived endorsement missing bitemporal period'
                        USING ERRCODE = 'KD001';
                END IF;
            END
            $verify$;
            """);

        migrationBuilder.EnableStandaloneTenantIsolation(
            "knowledge",
            ["archived_duty_endorsements", "archived_duty_endorsement_periods"]);

        migrationBuilder.DisableStandaloneBitemporalGuards("knowledge", "delegation_record_periods");

        migrationBuilder.DropTable(
            name: "delegation_record_periods");

        migrationBuilder.DropTable(
            name: "DelegationRecords");

        migrationBuilder.Sql(StandaloneTemporalSql.CreateAppendOnlyFunctionSql("knowledge"));
        migrationBuilder.Sql(StandaloneInsertOnlySql.CreateInsertOnlyFunctionSql("knowledge"));
        migrationBuilder.Sql(StandaloneTenantIsolationSql.GrantAppRoleSql("knowledge"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DisableStandaloneTenantIsolation(
            "knowledge",
            ["archived_duty_endorsements", "archived_duty_endorsement_periods"]);
        migrationBuilder.DisableStandaloneInsertOnlyGuards("knowledge", ["archived_duty_endorsements"]);
        migrationBuilder.DisableStandaloneBitemporalGuards("knowledge", "archived_duty_endorsement_periods");

        migrationBuilder.CreateTable(
            name: "DelegationRecords",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                BatchTransactionId = table.Column<string>(type: "text", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "text", nullable: false),
                Duties = table.Column<string>(type: "text", nullable: false),
                PiApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PiSignatureHash = table.Column<string>(type: "text", nullable: true),
                Role = table.Column<string>(type: "text", nullable: false),
                SignedOff = table.Column<bool>(type: "boolean", nullable: false),
                SiteId = table.Column<string>(type: "text", nullable: false),
                StaffName = table.Column<string>(type: "text", nullable: false),
                StaffUserId = table.Column<string>(type: "text", nullable: false),
                Status = table.Column<string>(type: "text", nullable: false),
                StudyId = table.Column<string>(type: "text", nullable: false),
                TaskCode = table.Column<string>(type: "text", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                _version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DelegationRecords", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "delegation_record_periods",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                BatchTransactionId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                DelegationRecordId = table.Column<string>(type: "text", nullable: false),
                Duties = table.Column<string>(type: "text", nullable: false),
                PiApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PiSignatureHash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                recorded_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                Role = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SignedOff = table.Column<bool>(type: "boolean", nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StaffUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                TaskCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                valid_period = table.Column<NpgsqlRange<DateTimeOffset>>(type: "tstzrange", nullable: false),
                _version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_delegation_record_periods", x => x.Id);
                table.ForeignKey(
                    name: "FK_delegation_record_periods_DelegationRecords_DelegationRecor~",
                    column: x => x.DelegationRecordId,
                    principalTable: "DelegationRecords",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_delegation_record_periods_DelegationRecordId",
            table: "delegation_record_periods",
            column: "DelegationRecordId");

        migrationBuilder.CreateIndex(
            name: "IX_delegation_record_periods_StudyCode_SiteCode",
            table: "delegation_record_periods",
            columns: new[] { "StudyCode", "SiteCode" });

        migrationBuilder.CreateIndex(
            name: "IX_delegation_record_periods_tenant_id",
            table: "delegation_record_periods",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_DelegationRecords_tenant_id",
            table: "DelegationRecords",
            column: "tenant_id");

        migrationBuilder.Sql("""
            INSERT INTO "knowledge"."DelegationRecords" (
                "Id", "BatchTransactionId", "CreatedAt", "CreatedBy", "Duties",
                "PiApprovedAt", "PiSignatureHash", "Role", "SignedOff", "SiteId",
                "StaffName", "StaffUserId", "Status", "StudyId", "TaskCode",
                tenant_id, _version
            )
            SELECT
                a."Id",
                a."BatchTransactionId",
                a."CreatedAt",
                a."CreatedBy",
                a."Duties",
                a."PiApprovedAt",
                a."PiSignatureHash",
                a."StaffRole",
                a."SignedOff",
                a."SiteId",
                a."StaffName",
                a."StaffUserId",
                a."Status",
                a."StudyId",
                a."TaskCode",
                a.tenant_id,
                a._version
            FROM "knowledge"."archived_duty_endorsements" a;

            INSERT INTO "knowledge"."delegation_record_periods" (
                "Id", "BatchTransactionId", "CreatedBy", "DelegationRecordId", "Duties",
                "PiApprovedAt", "PiSignatureHash", "ReasonForChange", recorded_period,
                "Role", "SignedOff", "SiteCode", "StaffName", "StaffUserId", "Status",
                "StudyCode", "TaskCode", tenant_id, valid_period, _version
            )
            SELECT
                CASE WHEN ap."Id" LIKE 'leg:%' THEN substr(ap."Id", 5) ELSE left(md5(ap."Id"), 36) END,
                ap."BatchTransactionId",
                ap."CreatedBy",
                ap."EndorsementId",
                ap."Duties",
                ap."PiApprovedAt",
                ap."PiSignatureHash",
                ap."ReasonForChange",
                ap.recorded_period,
                ap."StaffRole",
                ap."SignedOff",
                ap."SiteId",
                ap."StaffName",
                ap."StaffUserId",
                ap."Status",
                ap."StudyId",
                ap."TaskCode",
                ap.tenant_id,
                ap.valid_period,
                ap._version
            FROM "knowledge"."archived_duty_endorsement_periods" ap;
            """);

        migrationBuilder.EnableStandaloneTenantIsolation(
            "knowledge",
            ["DelegationRecords", "delegation_record_periods"]);
        migrationBuilder.EnableStandaloneBitemporalGuards("knowledge", "delegation_record_periods", "DelegationRecordId");

        migrationBuilder.DropTable(
            name: "archived_duty_endorsement_periods");

        migrationBuilder.DropTable(
            name: "archived_duty_endorsements");

        migrationBuilder.DropColumn(
            name: "ModulesJson",
            table: "TrainingCurricula");

        migrationBuilder.DropColumn(
            name: "PassingScore",
            table: "TrainingCurricula");

        migrationBuilder.DropColumn(
            name: "ProtocolVersionNumber",
            table: "TrainingCurricula");

        migrationBuilder.DropColumn(
            name: "QualificationCode",
            table: "TrainingCurricula");

        migrationBuilder.DropColumn(
            name: "QuizQuestionsJson",
            table: "TrainingCurricula");

        migrationBuilder.DropColumn(
            name: "EtmfDocumentId",
            table: "TrainingCertificates");

        migrationBuilder.DropColumn(
            name: "KernelArtifactVersionRef",
            table: "TrainingCertificates");

        migrationBuilder.DropColumn(
            name: "KernelQualificationRef",
            table: "TrainingCertificates");

        migrationBuilder.DropColumn(
            name: "EtmfDocumentId",
            table: "TrainingAssignments");

        migrationBuilder.DropColumn(
            name: "KernelArtifactVersionRef",
            table: "TrainingAssignments");

        migrationBuilder.DropColumn(
            name: "KernelQualificationRef",
            table: "TrainingAssignments");

        migrationBuilder.Sql(StandaloneTenantIsolationSql.GrantAppRoleSql("knowledge"));
    }
}
