using System;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Beacon.Persistence.Migrations;

/// <inheritdoc />
public partial class AddBeaconCoordinatorLivenessFallbacks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "beacon_coordinator_liveness_fallbacks",
            schema: "beacon",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_key = table.Column<Guid>(type: "uuid", nullable: false),
                site_key = table.Column<Guid>(type: "uuid", nullable: false),
                participant_key = table.Column<Guid>(type: "uuid", nullable: false),
                liveness_jti = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                protected_token_payload = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                coordinator_actor_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                issued_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                expires_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                consumed_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                superseded_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                created_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                created_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_beacon_coordinator_liveness_fallbacks", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_beacon_coordinator_liveness_fallbacks_scope_pending",
            schema: "beacon",
            table: "beacon_coordinator_liveness_fallbacks",
            columns: new[] { "tenant_id", "study_key", "participant_key", "consumed_at_utc", "superseded_at_utc" });

        migrationBuilder.CreateIndex(
            name: "UX_beacon_coordinator_liveness_fallbacks_tenant_jti",
            schema: "beacon",
            table: "beacon_coordinator_liveness_fallbacks",
            columns: new[] { "tenant_id", "liveness_jti" },
            unique: true);

        migrationBuilder.Sql(GxPTenantRlsSql.EnableForTenantColumn("beacon", "beacon_coordinator_liveness_fallbacks"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GxPTenantRlsSql.DisableForTenantColumn("beacon", "beacon_coordinator_liveness_fallbacks"));

        migrationBuilder.DropTable(
            name: "beacon_coordinator_liveness_fallbacks",
            schema: "beacon");
    }
}
