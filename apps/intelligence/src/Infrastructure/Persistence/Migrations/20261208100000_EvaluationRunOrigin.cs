using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Modules.Intelligence.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class EvaluationRunOrigin : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "origin",
            schema: "intelligence",
            table: "evaluation_runs",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "Imported");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "origin",
            schema: "intelligence",
            table: "evaluation_runs");
    }
}
