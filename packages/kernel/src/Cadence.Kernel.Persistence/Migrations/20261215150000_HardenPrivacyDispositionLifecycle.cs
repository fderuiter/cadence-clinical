using Cadence.Kernel.Persistence.IdentityVault;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <summary>
/// Hardens <c>identity_vault.privacy_dispositions</c> lifecycle with insert-only creation, guarded terminal
/// completion (SQLSTATE <c>KV004</c>), and explicit <c>fulfillment_mode</c> tracking (<c>CORE-NFR-714</c>).
/// </summary>
public partial class HardenPrivacyDispositionLifecycle : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.HardenPrivacyDispositionLifecycle();

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.RevertPrivacyDispositionLifecycle();
}
