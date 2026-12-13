using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddTemporalOffsetAndTimeZoneColumns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "time_zone",
            schema: "kernel",
            table: "study_sites",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "time_zone",
            schema: "kernel",
            table: "sites",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "observed_at_offset_minutes",
            schema: "kernel",
            table: "observations",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "observed_at_time_zone",
            schema: "kernel",
            table: "observations",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "recorded_at_offset_minutes",
            schema: "kernel",
            table: "observation_revisions",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "recorded_at_time_zone",
            schema: "kernel",
            table: "observation_revisions",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "status_since_offset_minutes",
            schema: "kernel",
            table: "enrollments",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "status_since_time_zone",
            schema: "kernel",
            table: "enrollments",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "status_since_offset_minutes",
            schema: "kernel",
            table: "enrollment_status_periods",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "status_since_time_zone",
            schema: "kernel",
            table: "enrollment_status_periods",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "collected_at_offset_minutes",
            schema: "kernel",
            table: "collection_instances",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "collected_at_time_zone",
            schema: "kernel",
            table: "collection_instances",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "opened_at_offset_minutes",
            schema: "kernel",
            table: "collection_instances",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "opened_at_time_zone",
            schema: "kernel",
            table: "collection_instances",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "time_zone",
            schema: "kernel",
            table: "study_sites");

        migrationBuilder.DropColumn(
            name: "time_zone",
            schema: "kernel",
            table: "sites");

        migrationBuilder.DropColumn(
            name: "observed_at_offset_minutes",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropColumn(
            name: "observed_at_time_zone",
            schema: "kernel",
            table: "observations");

        migrationBuilder.DropColumn(
            name: "recorded_at_offset_minutes",
            schema: "kernel",
            table: "observation_revisions");

        migrationBuilder.DropColumn(
            name: "recorded_at_time_zone",
            schema: "kernel",
            table: "observation_revisions");

        migrationBuilder.DropColumn(
            name: "status_since_offset_minutes",
            schema: "kernel",
            table: "enrollments");

        migrationBuilder.DropColumn(
            name: "status_since_time_zone",
            schema: "kernel",
            table: "enrollments");

        migrationBuilder.DropColumn(
            name: "status_since_offset_minutes",
            schema: "kernel",
            table: "enrollment_status_periods");

        migrationBuilder.DropColumn(
            name: "status_since_time_zone",
            schema: "kernel",
            table: "enrollment_status_periods");

        migrationBuilder.DropColumn(
            name: "collected_at_offset_minutes",
            schema: "kernel",
            table: "collection_instances");

        migrationBuilder.DropColumn(
            name: "collected_at_time_zone",
            schema: "kernel",
            table: "collection_instances");

        migrationBuilder.DropColumn(
            name: "opened_at_offset_minutes",
            schema: "kernel",
            table: "collection_instances");

        migrationBuilder.DropColumn(
            name: "opened_at_time_zone",
            schema: "kernel",
            table: "collection_instances");
    }
}
