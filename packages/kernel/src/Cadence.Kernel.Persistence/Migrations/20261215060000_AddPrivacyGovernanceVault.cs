using Cadence.Kernel.Persistence.IdentityVault;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <summary>
/// Additive <c>identity_vault</c> tables (<c>personal_field_inventory</c> and <c>privacy_dispositions</c>) with forced
/// PostgreSQL Row-Level Security and <c>SECURITY DEFINER</c> functions (<c>CORE-NFR-714</c>).
/// </summary>
public partial class AddPrivacyGovernanceVault : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreatePrivacyGovernanceVault();

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropPrivacyGovernanceVault();
}
