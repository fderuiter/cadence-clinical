using System;

using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Core.GxP.Persistence.Migrations;

/// <summary>
/// Creates the Core-owned <c>core.electronic_signature_receipts</c> table for durable 21 CFR Part 11
/// keyed HMAC-SHA256 electronic signature receipts bound to consumed <c>X-Sig-Token</c> <c>jti</c> values,
/// with forced PostgreSQL tenant RLS (<c>tenant_id = kernel.current_tenant_id()</c>).
/// </summary>
public sealed partial class AddCoreElectronicSignatureReceipts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.EnsureSchema(name: CoreSignatureTokenDbContext.CoreSchemaName);
        migrationBuilder.CreateTable(
            name: "electronic_signature_receipts",
            schema: CoreSignatureTokenDbContext.CoreSchemaName,
            columns: table => new
            {
                SignatureId = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                SignerId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                SignerDisplayName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Intent = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                TargetEntity = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                TargetEntityKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                TargetRevision = table.Column<int>(type: "integer", nullable: false),
                RecordDigest = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ReasonForChange = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                SignatureTokenId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                KeyId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SignatureHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SignedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_electronic_signature_receipts", x => x.SignatureId));

        migrationBuilder.CreateIndex(
            name: "IX_electronic_signature_receipts_tenant_id",
            schema: CoreSignatureTokenDbContext.CoreSchemaName,
            table: "electronic_signature_receipts",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "IX_electronic_signature_receipts_SignatureTokenId",
            schema: CoreSignatureTokenDbContext.CoreSchemaName,
            table: "electronic_signature_receipts",
            column: "SignatureTokenId");

        migrationBuilder.CreateIndex(
            name: "IX_electronic_signature_receipts_TargetEntity_TargetEntityKey",
            schema: CoreSignatureTokenDbContext.CoreSchemaName,
            table: "electronic_signature_receipts",
            columns: ["TargetEntity", "TargetEntityKey"]);

        migrationBuilder.EnableStandaloneTenantIsolation(
            CoreSignatureTokenDbContext.CoreSchemaName,
            ["electronic_signature_receipts"]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.DisableStandaloneTenantIsolation(
            CoreSignatureTokenDbContext.CoreSchemaName,
            ["electronic_signature_receipts"]);

        migrationBuilder.DropTable(
            name: "electronic_signature_receipts",
            schema: CoreSignatureTokenDbContext.CoreSchemaName);
    }
}
