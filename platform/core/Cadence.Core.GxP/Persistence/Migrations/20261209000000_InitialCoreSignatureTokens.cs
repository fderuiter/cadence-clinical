using System;

using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Core.GxP.Persistence.Migrations;

/// <summary>
/// Creates the Core-owned <c>core.consumed_signature_tokens</c> table used by the platform-wide durable
/// single-use signature token store.
/// </summary>
public sealed partial class InitialCoreSignatureTokens : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.EnsureSchema(name: CoreSignatureTokenDbContext.CoreSchemaName);
        migrationBuilder.CreateGxPProductSignatureTokens(CoreSignatureTokenDbContext.CoreSchemaName);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.DropTable(
            name: "consumed_signature_tokens",
            schema: CoreSignatureTokenDbContext.CoreSchemaName);
    }
}
