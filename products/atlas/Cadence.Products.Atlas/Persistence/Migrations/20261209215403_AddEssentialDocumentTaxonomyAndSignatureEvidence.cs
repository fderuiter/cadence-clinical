using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Products.Atlas.Persistence.Migrations;

/// <inheritdoc />
public partial class AddEssentialDocumentTaxonomyAndSignatureEvidence : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ArtifactName",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "character varying(256)",
            maxLength: 256,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "SignatureManifestation",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "character varying(1024)",
            maxLength: 1024,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SignatureReceiptId",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "SignedAtUtc",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Signer",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Status",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "APPROVED");

        migrationBuilder.AddColumn<string>(
            name: "TmfSection",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "01.01");

        migrationBuilder.AddColumn<int>(
            name: "TmfZone",
            schema: "atlas",
            table: "atlas_essential_document_records",
            type: "integer",
            nullable: false,
            defaultValue: 1);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ArtifactName",
            schema: "atlas",
            table: "atlas_essential_document_records");

        migrationBuilder.DropColumn(
            name: "SignatureManifestation",
            schema: "atlas",
            table: "atlas_essential_document_records");

        migrationBuilder.DropColumn(
            name: "SignatureReceiptId",
            schema: "atlas",
            table: "atlas_essential_document_records");

        migrationBuilder.DropColumn(
            name: "SignedAtUtc",
            schema: "atlas",
            table: "atlas_essential_document_records");

        migrationBuilder.DropColumn(
            name: "Signer",
            schema: "atlas",
            table: "atlas_essential_document_records");

        migrationBuilder.DropColumn(
            name: "Status",
            schema: "atlas",
            table: "atlas_essential_document_records");

        migrationBuilder.DropColumn(
            name: "TmfSection",
            schema: "atlas",
            table: "atlas_essential_document_records");

        migrationBuilder.DropColumn(
            name: "TmfZone",
            schema: "atlas",
            table: "atlas_essential_document_records");
    }
}
