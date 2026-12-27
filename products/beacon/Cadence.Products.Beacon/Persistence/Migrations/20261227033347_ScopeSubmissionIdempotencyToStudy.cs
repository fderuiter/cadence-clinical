using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Beacon.Persistence.Migrations;

/// <summary>
/// Scopes submission idempotency to the study, so the same key in two studies names two submissions
/// (ADR-COMPLIANCE-20261227-beacon-study-scoped-submission-idempotency). Also creates three indexes that the model has
/// declared since <see cref="InitialBeaconSchema"/> but no migration ever created, with the consent form added to the
/// re-consent key. No row is rewritten: each unique index either fits the stored rows or stops the migration with
/// nothing changed.
/// </summary>
public partial class ScopeSubmissionIdempotencyToStudy : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_beacon_epro_submissions_tenant_id_participant_key_Idempoten~",
            schema: "beacon",
            table: "beacon_epro_submissions");

        migrationBuilder.CreateIndex(
            name: "UX_beacon_epro_submissions_study_idempotency",
            schema: "beacon",
            table: "beacon_epro_submissions",
            columns: ["tenant_id", "study_key", "participant_key", "IdempotencyKey"],
            unique: true);

        // The model snapshot listed a study-blind index on this table, but the database never had one to drop.
        migrationBuilder.CreateIndex(
            name: "UX_beacon_offline_submission_receipts_study_idempotency",
            schema: "beacon",
            table: "beacon_offline_submission_receipts",
            columns: ["tenant_id", "study_key", "participant_key", "IdempotencyKey"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_beacon_reconsent_requirements_participant_form_revision",
            schema: "beacon",
            table: "beacon_reconsent_requirements",
            columns: ["tenant_id", "study_key", "participant_key", "TemplateCode", "RequiredRevision"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_beacon_consent_records_tenant_id_study_key_participant_key",
            schema: "beacon",
            table: "beacon_consent_records",
            columns: ["tenant_id", "study_key", "participant_key"]);
    }

    /// <summary>
    /// Restores the study-blind ePRO key. PostgreSQL refuses this once two studies share an idempotency key, which
    /// keeps both submissions rather than dropping one.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_beacon_consent_records_tenant_id_study_key_participant_key",
            schema: "beacon",
            table: "beacon_consent_records");

        migrationBuilder.DropIndex(
            name: "UX_beacon_reconsent_requirements_participant_form_revision",
            schema: "beacon",
            table: "beacon_reconsent_requirements");

        migrationBuilder.DropIndex(
            name: "UX_beacon_offline_submission_receipts_study_idempotency",
            schema: "beacon",
            table: "beacon_offline_submission_receipts");

        migrationBuilder.DropIndex(
            name: "UX_beacon_epro_submissions_study_idempotency",
            schema: "beacon",
            table: "beacon_epro_submissions");

        migrationBuilder.CreateIndex(
            name: "IX_beacon_epro_submissions_tenant_id_participant_key_Idempoten~",
            schema: "beacon",
            table: "beacon_epro_submissions",
            columns: ["tenant_id", "participant_key", "IdempotencyKey"],
            unique: true);
    }
}
