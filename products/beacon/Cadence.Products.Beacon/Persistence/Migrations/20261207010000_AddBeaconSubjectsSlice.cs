using System;

using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Beacon.Persistence.Migrations;

/// <inheritdoc />
public partial class AddBeaconSubjectsSlice : Migration
{
    private static readonly string[] TenantAndSubjectCode = ["tenant_id", "SubjectCode"];
    private static readonly string[] TenantStudyEnrollmentIndex = ["tenant_id", "StudyCode", "EnrollmentIndex"];
    private static readonly string[] TenantStudySiteStatusIndex = ["tenant_id", "StudyCode", "SiteCode", "Status", "EnrollmentIndex"];
    private static readonly string[] TenantKernelEnrollment = ["tenant_id", "kernel_enrollment_id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "beacon");

        migrationBuilder.Sql(
            """
            ALTER TABLE beacon.audit_log_entries
                ADD COLUMN IF NOT EXISTS "ChangesJson" text NULL,
                ADD COLUMN IF NOT EXISTS "VersionIndex" bigint NOT NULL DEFAULT 1;
            CREATE INDEX IF NOT EXISTS "IX_audit_log_entries_tenant_id"
                ON beacon.audit_log_entries (tenant_id);
            """);

        migrationBuilder.CreateTable(
            name: "clinical_subjects",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                SiteCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                EnrollmentIndex = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                EncryptedDemographics = table.Column<string>(type: "text", nullable: true),
                kernel_enrollment_id = table.Column<Guid>(type: "uuid", nullable: true),
                strat_factors = table.Column<string>(type: "jsonb", nullable: false),
                IsUnblinded = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                UnblindedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                UnblindedReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                UnblindedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_clinical_subjects", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "subject_consents",
            schema: "beacon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ProtocolVersion_StudyCode = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ProtocolVersion_VersionTag = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ProtocolVersion_VersionIndex = table.Column<int>(type: "integer", nullable: false),
                IcfSigned = table.Column<bool>(type: "boolean", nullable: false),
                IcfSignedDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RequiresReconsent = table.Column<bool>(type: "boolean", nullable: false),
                IsPaperOverride = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_subject_consents", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_clinical_subjects_tenant_id_SubjectCode",
            schema: "beacon",
            table: "clinical_subjects",
            columns: TenantAndSubjectCode,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_clinical_subjects_tenant_id_StudyCode_EnrollmentIndex",
            schema: "beacon",
            table: "clinical_subjects",
            columns: TenantStudyEnrollmentIndex,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_clinical_subjects_tenant_id_StudyCode_SiteCode_Status_Enroll~",
            schema: "beacon",
            table: "clinical_subjects",
            columns: TenantStudySiteStatusIndex);

        migrationBuilder.CreateIndex(
            name: "IX_clinical_subjects_tenant_id_kernel_enrollment_id",
            schema: "beacon",
            table: "clinical_subjects",
            columns: TenantKernelEnrollment);

        migrationBuilder.CreateIndex(
            name: "IX_subject_consents_tenant_id_SubjectCode",
            schema: "beacon",
            table: "subject_consents",
            columns: TenantAndSubjectCode);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "clinical_subjects"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "subject_consents"));
        migrationBuilder.CreateGxPProductSignatureTokens("beacon");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "subject_consents"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "clinical_subjects"));

        migrationBuilder.DropTable(name: "consumed_signature_tokens", schema: "beacon");
        migrationBuilder.DropTable(name: "subject_consents", schema: "beacon");
        migrationBuilder.DropTable(name: "clinical_subjects", schema: "beacon");
    }
}
