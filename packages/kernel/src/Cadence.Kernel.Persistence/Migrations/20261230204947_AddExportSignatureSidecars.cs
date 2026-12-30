using System;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Kernel.Persistence.Migrations;

/// <inheritdoc />
public partial class AddExportSignatureSidecars : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "export_signature_sidecars",
            schema: "kernel",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                study_id = table.Column<Guid>(type: "uuid", nullable: false),
                artifact_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                payload_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                content_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                subject_ref = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                generated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                valid_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                known_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                disclosure = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                hidden_more_exist = table.Column<bool>(type: "boolean", nullable: false),
                key_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                algorithm = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                envelope_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                signature_base64 = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_export_signature_sidecars", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_export_signature_sidecars_tenant_id_created_at_utc",
            schema: "kernel",
            table: "export_signature_sidecars",
            columns: new[] { "tenant_id", "created_at_utc" });

        migrationBuilder.CreateIndex(
            name: "UX_export_signature_sidecars_tenant_study_version",
            schema: "kernel",
            table: "export_signature_sidecars",
            columns: new[] { "tenant_id", "study_id", "artifact_version_id" },
            unique: true);

        migrationBuilder.EnableTenantIsolation("kernel", "export_signature_sidecars");
        migrationBuilder.CreateInsertOnlyGuards("kernel", "export_signature_sidecars");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropInsertOnlyGuards("kernel", "export_signature_sidecars");
        migrationBuilder.DisableTenantIsolation("kernel", "export_signature_sidecars");

        migrationBuilder.DropTable(
            name: "export_signature_sidecars",
            schema: "kernel");
    }
}
