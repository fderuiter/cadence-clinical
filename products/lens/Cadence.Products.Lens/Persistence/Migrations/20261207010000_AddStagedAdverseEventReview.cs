using System;

using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Products.Lens.Persistence.Migrations;

/// <summary>Adds staged adverse event toxicity reviews, durable signature tokens, and forced tenant RLS.</summary>
public sealed partial class AddStagedAdverseEventReview : Migration
{
    private const string Schema = LensDbContext.LensSchemaName;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "staged_adverse_event_reviews",
            schema: Schema,
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: true),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                visit_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                observation_revision_id = table.Column<Guid>(type: "uuid", nullable: true),
                TestCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TestName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                LabValue = table.Column<double>(type: "double precision", nullable: false),
                Unit = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CtcaeGrade = table.Column<int>(type: "integer", nullable: false),
                GradingScale = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ToxicityTerm = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ClinicalDescription = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                IsHysLawWarning = table.Column<bool>(type: "boolean", nullable: false),
                IsDeltaCheckAlert = table.Column<bool>(type: "boolean", nullable: false),
                DeltaPercentage = table.Column<double>(type: "double precision", nullable: true),
                ReviewStatus = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ReviewedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                InvestigatorNotes = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                VersionIndex = table.Column<long>(type: "bigint", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_staged_adverse_event_reviews", row => row.Id));

        migrationBuilder.CreateIndex(
            name: "IX_staged_adverse_event_reviews_tenant_id_study_key_site_key_ReviewStatus",
            schema: Schema,
            table: "staged_adverse_event_reviews",
            columns: ["tenant_id", "study_key", "site_key", "ReviewStatus"]);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn(Schema, "staged_adverse_event_reviews"));
        migrationBuilder.CreateGxPProductSignatureTokens(Schema);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn(Schema, "staged_adverse_event_reviews"));
        migrationBuilder.DropTable("consumed_signature_tokens", Schema);
        migrationBuilder.DropTable("staged_adverse_event_reviews", Schema);
    }
}
