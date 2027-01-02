using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <summary>
/// Backfills pre-upgrade <c>kernel.study_sites</c> rows that already hold participant enrollments from
/// <c>Selected</c> to <c>Active</c> with an audited <c>reason_for_change</c> and incremented <c>version_index</c>,
/// iterating per tenant under forced Row-Level Security (<c>ADR-2250</c>).
/// Sites without enrollments remain <c>Selected</c>, and explicitly deactivated sites (e.g. <c>Suspended</c> or
/// <c>Closed</c>) are never reactivated.
/// </summary>
public partial class BackfillActiveStudySitesWithEnrollments : Migration
{
    /// <summary>Audited reason recorded on pre-upgrade study sites activated by this migration.</summary>
    public const string BackfillReason =
        "Backfilled pre-upgrade active site status for study site with existing enrollments (system:migration:BackfillActiveStudySitesWithEnrollments)";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            $"""
            DO $$
            DECLARE
                v_tenant_id uuid;
            BEGIN
                FOR v_tenant_id IN SELECT kernel.tenant_ids() LOOP
                    PERFORM pg_catalog.set_config('cadence.tenant_id', v_tenant_id::text, true);

                    UPDATE kernel.study_sites AS ss
                    SET status = 'Active',
                        reason_for_change = '{BackfillReason}',
                        version_index = ss.version_index + 1
                    WHERE ss.tenant_id = v_tenant_id
                      AND ss.status = 'Selected'
                      AND EXISTS (
                          SELECT 1
                          FROM kernel.enrollments AS e
                          WHERE e.tenant_id = ss.tenant_id
                            AND e.study_site_id = ss.id
                      );
                END LOOP;
                PERFORM pg_catalog.set_config('cadence.tenant_id', '', true);
            END $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Forward-only data remediation: reverting backfilled site activations cannot safely distinguish
        // sites that subsequently accepted post-upgrade clinical capture and would re-block active studies.
    }
}
