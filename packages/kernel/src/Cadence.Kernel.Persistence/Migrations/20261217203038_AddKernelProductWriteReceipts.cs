using System;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddKernelProductWriteReceipts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "product_write_receipts",
            schema: "kernel",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                schema_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                entity_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                entity_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                version_index = table.Column<long>(type: "bigint", nullable: false),
                action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                block_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_product_write_receipts", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_product_write_receipts_tenant_id_recorded_at_utc_schema_name",
            schema: "kernel",
            table: "product_write_receipts",
            columns: new[] { "tenant_id", "recorded_at_utc", "schema_name" });

        migrationBuilder.CreateIndex(
            name: "UX_product_write_receipts_natural_key",
            schema: "kernel",
            table: "product_write_receipts",
            columns: new[] { "tenant_id", "schema_name", "entity_name", "entity_id", "version_index", "block_hash" },
            unique: true);

        migrationBuilder.EnableTenantIsolation("kernel", "product_write_receipts");
        migrationBuilder.EnableProductWriteReceiptBlindingBarrier("kernel");
        migrationBuilder.CreateInsertOnlyGuards("kernel", "product_write_receipts");
        migrationBuilder.Sql(RecoveryEpochSql.CreateFencingTrigger("kernel", "product_write_receipts"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RecoveryEpochSql.DropFencingTrigger("kernel", "product_write_receipts"));
        migrationBuilder.DropInsertOnlyGuards("kernel", "product_write_receipts");
        migrationBuilder.DisableProductWriteReceiptBlindingBarrier("kernel");
        migrationBuilder.DisableTenantIsolation("kernel", "product_write_receipts");

        migrationBuilder.DropTable(
            name: "product_write_receipts",
            schema: "kernel");
    }
}
