using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddLosslessFhirTemporalColumns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<DateTimeOffset>(
            name: "SourceTimestamp",
            table: "ehr_reconciliation_candidates",
            type: "timestamp with time zone",
            nullable: true,
            oldClrType: typeof(DateTimeOffset),
            oldType: "timestamp with time zone");

        migrationBuilder.AddColumn<short>(
            name: "SourceOffsetMinutes",
            table: "ehr_reconciliation_candidates",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SourceTimeZone",
            table: "ehr_reconciliation_candidates",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SourceTimestampPrecision",
            table: "ehr_reconciliation_candidates",
            type: "character varying(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SourceTimestampRaw",
            table: "ehr_reconciliation_candidates",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SourceOffsetMinutes",
            table: "ehr_reconciliation_candidates");

        migrationBuilder.DropColumn(
            name: "SourceTimeZone",
            table: "ehr_reconciliation_candidates");

        migrationBuilder.DropColumn(
            name: "SourceTimestampPrecision",
            table: "ehr_reconciliation_candidates");

        migrationBuilder.DropColumn(
            name: "SourceTimestampRaw",
            table: "ehr_reconciliation_candidates");

        migrationBuilder.AlterColumn<DateTimeOffset>(
            name: "SourceTimestamp",
            table: "ehr_reconciliation_candidates",
            type: "timestamp with time zone",
            nullable: false,
            defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
            oldClrType: typeof(DateTimeOffset),
            oldType: "timestamp with time zone",
            oldNullable: true);
    }
}
