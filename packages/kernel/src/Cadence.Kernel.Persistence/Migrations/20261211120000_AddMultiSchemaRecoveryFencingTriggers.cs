using Cadence.Kernel.Persistence.Recovery;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <summary>
/// Hardens <c>kernel.enforce_write_authority_epoch()</c> with <c>SECURITY DEFINER</c> and idempotently attaches
/// <c>KF001</c> write-authority epoch fencing triggers across <c>core.*</c> and all governed product
/// <c>audit_log_entries</c> tables (<c>CORE-NFR-704</c>).
/// </summary>
public partial class AddMultiSchemaRecoveryFencingTriggers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(MultiSchemaRecoveryFencingSql.BuildInstallAllTriggersSql("kernel"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(MultiSchemaRecoveryFencingSql.BuildDropAllTriggersSql());
    }
}
