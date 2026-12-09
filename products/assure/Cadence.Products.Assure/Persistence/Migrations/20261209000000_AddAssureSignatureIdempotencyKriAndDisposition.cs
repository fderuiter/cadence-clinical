using System;

using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Assure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAssureSignatureIdempotencyKriAndDisposition : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ChangesJson",
            schema: "assure",
            table: "audit_log_entries",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "VersionIndex",
            schema: "assure",
            table: "audit_log_entries",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.CreateGxPProductSignatureTokens("assure");

        migrationBuilder.CreateTable(
            name: "assure_idempotency_records",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                EndpointKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                IdempotencyKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                StatusCode = table.Column<int>(type: "integer", nullable: false),
                ResponseBodyJson = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assure_idempotency_records", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_assure_idempotency_records_tenant_id_EndpointKey_IdempotencyKey",
            schema: "assure",
            table: "assure_idempotency_records",
            columns: new[] { "tenant_id", "EndpointKey", "IdempotencyKey" },
            unique: true);

        migrationBuilder.CreateTable(
            name: "assure_kri_policies",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                PolicyCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                MeasureType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DenominatorUnit = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                GroupingLevel = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ComparisonMethod = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                WarningThreshold = table.Column<decimal>(type: "numeric", nullable: false),
                SevereThreshold = table.Column<decimal>(type: "numeric", nullable: false),
                MinimumAccrualSupport = table.Column<decimal>(type: "numeric", nullable: false),
                Weight = table.Column<decimal>(type: "numeric", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assure_kri_policies", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_assure_kri_policies_tenant_id_study_key_PolicyCode",
            schema: "assure",
            table: "assure_kri_policies",
            columns: new[] { "tenant_id", "study_key", "PolicyCode" },
            unique: true);

        migrationBuilder.CreateTable(
            name: "assure_kri_measure_mappings",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                policy_id = table.Column<Guid>(type: "uuid", nullable: false),
                MappingCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                InputDomain = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ParticipantIdField = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                GroupField = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                NumeratorExpression = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                DenominatorExpression = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                FieldTransformationsJson = table.Column<string>(type: "text", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assure_kri_measure_mappings", x => x.Id);
                table.ForeignKey(
                    name: "FK_assure_kri_measure_mappings_assure_kri_policies_policy_id",
                    column: x => x.policy_id,
                    principalSchema: "assure",
                    principalTable: "assure_kri_policies",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_assure_kri_measure_mappings_tenant_id_study_key_MappingCode",
            schema: "assure",
            table: "assure_kri_measure_mappings",
            columns: new[] { "tenant_id", "study_key", "MappingCode" },
            unique: true);

        migrationBuilder.CreateTable(
            name: "assure_kri_signal_evaluations",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                policy_id = table.Column<Guid>(type: "uuid", nullable: false),
                SnapshotLabel = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                StudyMeanRate = table.Column<decimal>(type: "numeric", nullable: false),
                CompositeRiskScore = table.Column<decimal>(type: "numeric", nullable: false),
                WarningGroupCount = table.Column<int>(type: "integer", nullable: false),
                SevereGroupCount = table.Column<int>(type: "integer", nullable: false),
                InsufficientAccrualGroupCount = table.Column<int>(type: "integer", nullable: false),
                DeltaFromPriorCompositeScore = table.Column<decimal>(type: "numeric", nullable: true),
                GroupResultsJson = table.Column<string>(type: "text", nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                EvaluatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assure_kri_signal_evaluations", x => x.Id);
                table.ForeignKey(
                    name: "FK_assure_kri_signal_evaluations_assure_kri_policies_policy_id",
                    column: x => x.policy_id,
                    principalSchema: "assure",
                    principalTable: "assure_kri_policies",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_assure_kri_signal_evaluations_tenant_id_study_key_policy_id_EvaluatedAtUtc",
            schema: "assure",
            table: "assure_kri_signal_evaluations",
            columns: new[] { "tenant_id", "study_key", "policy_id", "EvaluatedAtUtc" });

        migrationBuilder.CreateTable(
            name: "assure_kri_signal_reviews",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                evaluation_id = table.Column<Guid>(type: "uuid", nullable: false),
                GroupCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Decision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Rationale = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                linked_capa_id = table.Column<Guid>(type: "uuid", nullable: true),
                ReviewedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ReviewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assure_kri_signal_reviews", x => x.Id);
                table.ForeignKey(
                    name: "FK_assure_kri_signal_reviews_assure_kri_signal_evaluations_evaluation_id",
                    column: x => x.evaluation_id,
                    principalSchema: "assure",
                    principalTable: "assure_kri_signal_evaluations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_assure_kri_signal_reviews_assure_capa_records_linked_capa_id",
                    column: x => x.linked_capa_id,
                    principalSchema: "assure",
                    principalTable: "assure_capa_records",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_assure_kri_signal_reviews_tenant_id_study_key_evaluation_id",
            schema: "assure",
            table: "assure_kri_signal_reviews",
            columns: new[] { "tenant_id", "study_key", "evaluation_id" });

        migrationBuilder.CreateTable(
            name: "assure_release_dispositions",
            schema: "assure",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                UseRevision = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                RiskLevel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                DispositionStatus = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ReleaseApproved = table.Column<bool>(type: "boolean", nullable: false),
                OpenBlockingCapaCount = table.Column<int>(type: "integer", nullable: false),
                UnresolvedSevereKriCount = table.Column<int>(type: "integer", nullable: false),
                ControlEvidenceSummary = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                ResidualRiskRationale = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                HoldOrPendingBasis = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                LinkedEvidenceJson = table.Column<string>(type: "text", nullable: false),
                ApproverDisplayName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                SignatureReceiptId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                AuditBlockHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                DecidedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_assure_release_dispositions", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_assure_release_dispositions_tenant_id_study_key_UseRevision_DecidedAtUtc",
            schema: "assure",
            table: "assure_release_dispositions",
            columns: new[] { "tenant_id", "study_key", "UseRevision", "DecidedAtUtc" });

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "assure_idempotency_records"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "assure_kri_policies"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "assure_kri_measure_mappings"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "assure_kri_signal_evaluations"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "assure_kri_signal_reviews"));
        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("assure", "assure_release_dispositions"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "assure_release_dispositions"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "assure_kri_signal_reviews"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "assure_kri_signal_evaluations"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "assure_kri_measure_mappings"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "assure_kri_policies"));
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("assure", "assure_idempotency_records"));

        migrationBuilder.DropTable(name: "assure_release_dispositions", schema: "assure");
        migrationBuilder.DropTable(name: "assure_kri_signal_reviews", schema: "assure");
        migrationBuilder.DropTable(name: "assure_kri_signal_evaluations", schema: "assure");
        migrationBuilder.DropTable(name: "assure_kri_measure_mappings", schema: "assure");
        migrationBuilder.DropTable(name: "assure_kri_policies", schema: "assure");
        migrationBuilder.DropTable(name: "assure_idempotency_records", schema: "assure");
        migrationBuilder.DropTable(name: "consumed_signature_tokens", schema: "assure");
        migrationBuilder.DropColumn(name: "VersionIndex", schema: "assure", table: "audit_log_entries");
        migrationBuilder.DropColumn(name: "ChangesJson", schema: "assure", table: "audit_log_entries");
    }
}
