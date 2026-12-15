using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Atlas.Persistence.Migrations;

/// <summary>
/// Adds the nullable <c>kernel_grant_id</c> column and tenant/grant index to
/// <c>atlas.atlas_doa_assignment_records</c> for durable Core Kernel Trust Authority correlation.
/// </summary>
public sealed partial class AddAtlasDoaKernelGrantId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "kernel_grant_id",
            schema: "atlas",
            table: "atlas_doa_assignment_records",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_atlas_doa_assignment_records_tenant_id_kernel_grant_id",
            schema: "atlas",
            table: "atlas_doa_assignment_records",
            columns: new[] { "tenant_id", "kernel_grant_id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_atlas_doa_assignment_records_tenant_id_kernel_grant_id",
            schema: "atlas",
            table: "atlas_doa_assignment_records");

        migrationBuilder.DropColumn(
            name: "kernel_grant_id",
            schema: "atlas",
            table: "atlas_doa_assignment_records");
    }
}
