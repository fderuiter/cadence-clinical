using System;

using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Atlas.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAtlasGreenlightCertificationAndSignatureTokens : Migration
{
    private static readonly string[] GreenlightCodeLookupColumns = ["tenant_id", "StudyCode", "SiteCode"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CertifiedAtUtc",
            schema: "atlas",
            table: "atlas_site_greenlight_records",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CertifiedBy",
            schema: "atlas",
            table: "atlas_site_greenlight_records",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "GreenlightToken",
            schema: "atlas",
            table: "atlas_site_greenlight_records",
            type: "character varying(2048)",
            maxLength: 2048,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsOverridden",
            schema: "atlas",
            table: "atlas_site_greenlight_records",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "OverrideJustification",
            schema: "atlas",
            table: "atlas_site_greenlight_records",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SignatureReceiptId",
            schema: "atlas",
            table: "atlas_site_greenlight_records",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SiteCode",
            schema: "atlas",
            table: "atlas_site_greenlight_records",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "StudyCode",
            schema: "atlas",
            table: "atlas_site_greenlight_records",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.CreateGxPProductSignatureTokens(AtlasDbContext.AtlasSchemaName);

        migrationBuilder.CreateIndex(
            name: "IX_atlas_site_greenlight_records_tenant_id_StudyCode_SiteCode",
            schema: "atlas",
            table: "atlas_site_greenlight_records",
            columns: GreenlightCodeLookupColumns);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "consumed_signature_tokens",
            schema: "atlas");

        migrationBuilder.DropIndex(
            name: "IX_atlas_site_greenlight_records_tenant_id_StudyCode_SiteCode",
            schema: "atlas",
            table: "atlas_site_greenlight_records");

        migrationBuilder.DropColumn(
            name: "CertifiedAtUtc",
            schema: "atlas",
            table: "atlas_site_greenlight_records");

        migrationBuilder.DropColumn(
            name: "CertifiedBy",
            schema: "atlas",
            table: "atlas_site_greenlight_records");

        migrationBuilder.DropColumn(
            name: "GreenlightToken",
            schema: "atlas",
            table: "atlas_site_greenlight_records");

        migrationBuilder.DropColumn(
            name: "IsOverridden",
            schema: "atlas",
            table: "atlas_site_greenlight_records");

        migrationBuilder.DropColumn(
            name: "OverrideJustification",
            schema: "atlas",
            table: "atlas_site_greenlight_records");

        migrationBuilder.DropColumn(
            name: "SignatureReceiptId",
            schema: "atlas",
            table: "atlas_site_greenlight_records");

        migrationBuilder.DropColumn(
            name: "SiteCode",
            schema: "atlas",
            table: "atlas_site_greenlight_records");

        migrationBuilder.DropColumn(
            name: "StudyCode",
            schema: "atlas",
            table: "atlas_site_greenlight_records");
    }
}
