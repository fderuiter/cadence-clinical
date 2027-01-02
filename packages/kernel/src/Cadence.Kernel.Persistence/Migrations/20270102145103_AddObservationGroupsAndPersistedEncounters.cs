using System;

using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddObservationGroupsAndPersistedEncounters : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "encounter_id",
            schema: "kernel",
            table: "observations",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "is_group",
            schema: "kernel",
            table: "observations",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "parent_group_id",
            schema: "kernel",
            table: "observations",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "clinical_visits",
            schema: "kernel",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                participant_id = table.Column<Guid>(type: "uuid", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                stopped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                is_voided = table.Column<bool>(type: "boolean", nullable: false),
                void_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_clinical_visits", x => x.id);
                table.UniqueConstraint("AK_clinical_visits_tenant_id_id", x => new { x.tenant_id, x.id });
                table.ForeignKey(
                    name: "FK_clinical_visits_participants_tenant_id_participant_id",
                    columns: x => new { x.tenant_id, x.participant_id },
                    principalSchema: "kernel",
                    principalTable: "participants",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_clinical_visits_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "clinical_encounters",
            schema: "kernel",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                participant_id = table.Column<Guid>(type: "uuid", nullable: false),
                encounter_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                visit_id = table.Column<Guid>(type: "uuid", nullable: true),
                is_voided = table.Column<bool>(type: "boolean", nullable: false),
                void_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                voided_by = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_clinical_encounters", x => x.id);
                table.UniqueConstraint("AK_clinical_encounters_tenant_id_id", x => new { x.tenant_id, x.id });
                table.ForeignKey(
                    name: "FK_clinical_encounters_clinical_visits_tenant_id_visit_id",
                    columns: x => new { x.tenant_id, x.visit_id },
                    principalSchema: "kernel",
                    principalTable: "clinical_visits",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_clinical_encounters_participants_tenant_id_participant_id",
                    columns: x => new { x.tenant_id, x.participant_id },
                    principalSchema: "kernel",
                    principalTable: "participants",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_clinical_encounters_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "encounter_participations",
            schema: "kernel",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                encounter_id = table.Column<Guid>(type: "uuid", nullable: false),
                provider_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                role = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                is_voided = table.Column<bool>(type: "boolean", nullable: false),
                voided_by_encounter = table.Column<bool>(type: "boolean", nullable: false),
                void_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                voided_by = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_encounter_participations", x => x.id);
                table.ForeignKey(
                    name: "FK_encounter_participations_clinical_encounters_tenant_id_enco~",
                    columns: x => new { x.tenant_id, x.encounter_id },
                    principalSchema: "kernel",
                    principalTable: "clinical_encounters",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_encounter_participations_tenants_tenant_id",
                    column: x => x.tenant_id,
                    principalSchema: "kernel",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_observations_tenant_id_encounter_id",
            schema: "kernel",
            table: "observations",
            columns: new[] { "tenant_id", "encounter_id" });

        migrationBuilder.CreateIndex(
            name: "IX_observations_tenant_id_parent_group_id",
            schema: "kernel",
            table: "observations",
            columns: new[] { "tenant_id", "parent_group_id" });

        migrationBuilder.AddCheckConstraint(
            name: "ck_observations_no_self_parent",
            schema: "kernel",
            table: "observations",
            sql: "parent_group_id IS NULL OR parent_group_id <> id");

        migrationBuilder.CreateIndex(
            name: "IX_clinical_encounters_tenant_id_participant_id",
            schema: "kernel",
            table: "clinical_encounters",
            columns: new[] { "tenant_id", "participant_id" });

        migrationBuilder.CreateIndex(
            name: "IX_clinical_encounters_tenant_id_visit_id",
            schema: "kernel",
            table: "clinical_encounters",
            columns: new[] { "tenant_id", "visit_id" });

        migrationBuilder.CreateIndex(
            name: "IX_clinical_visits_tenant_id_participant_id",
            schema: "kernel",
            table: "clinical_visits",
            columns: new[] { "tenant_id", "participant_id" });

        migrationBuilder.CreateIndex(
            name: "IX_encounter_participations_tenant_id_encounter_id",
            schema: "kernel",
            table: "encounter_participations",
            columns: new[] { "tenant_id", "encounter_id" });

        migrationBuilder.AddForeignKey(
            name: "FK_observations_clinical_encounters_tenant_id_encounter_id",
            schema: "kernel",
            table: "observations",
            columns: new[] { "tenant_id", "encounter_id" },
            principalSchema: "kernel",
            principalTable: "clinical_encounters",
            principalColumns: new[] { "tenant_id", "id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_observations_observations_tenant_id_parent_group_id",
            schema: "kernel",
            table: "observations",
            columns: new[] { "tenant_id", "parent_group_id" },
            principalSchema: "kernel",
            principalTable: "observations",
            principalColumns: new[] { "tenant_id", "id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.EnableTenantIsolation(
            "kernel",
            "clinical_visits",
            "clinical_encounters",
            "encounter_participations");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_observations_clinical_encounters_tenant_id_encounter_id",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropForeignKey(
            name: "FK_observations_observations_tenant_id_parent_group_id",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropTable(
            name: "encounter_participations",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "clinical_encounters",
            schema: "kernel");

        migrationBuilder.DropTable(
            name: "clinical_visits",
            schema: "kernel");

        migrationBuilder.DropIndex(
            name: "IX_observations_tenant_id_encounter_id",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropIndex(
            name: "IX_observations_tenant_id_parent_group_id",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropCheckConstraint(
            name: "ck_observations_no_self_parent",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropColumn(
            name: "encounter_id",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropColumn(
            name: "is_group",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropColumn(
            name: "parent_group_id",
            schema: "kernel",
            table: "observations");
    }
}
