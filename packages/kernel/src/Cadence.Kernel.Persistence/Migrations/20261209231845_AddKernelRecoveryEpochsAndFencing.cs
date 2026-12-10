using System;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Recovery;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddKernelRecoveryEpochsAndFencing : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "recovery_epochs",
            schema: "kernel",
            columns: table => new
            {
                epoch_number = table.Column<long>(type: "bigint", nullable: false),
                backup_id = table.Column<Guid>(type: "uuid", nullable: false),
                certificate_id = table.Column<Guid>(type: "uuid", nullable: false),
                candidate_digest = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                activated_by = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reason_for_change = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_recovery_epochs", x => x.epoch_number);
            });

        migrationBuilder.CreateIndex(
            name: "IX_recovery_epochs_backup_id",
            schema: "kernel",
            table: "recovery_epochs",
            column: "backup_id");

        migrationBuilder.CreateIndex(
            name: "IX_recovery_epochs_certificate_id",
            schema: "kernel",
            table: "recovery_epochs",
            column: "certificate_id",
            unique: true);

        migrationBuilder.CreateInsertOnlyGuards("kernel", "recovery_epochs");
        migrationBuilder.EnableRecoveryEpochFencing("kernel");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DisableRecoveryEpochFencing("kernel");
        migrationBuilder.DropInsertOnlyGuards("kernel", "recovery_epochs");

        migrationBuilder.DropTable(
            name: "recovery_epochs",
            schema: "kernel");
    }
}
