using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cadence.Apps.Etmf.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddDurableSignatureTokensAndRevisionSignatures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SignatureManifestation",
            table: "tmf_document_revisions",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Signer",
            table: "tmf_document_revisions",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "SigningTimestamp",
            table: "tmf_document_revisions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "consumed_signature_tokens",
            columns: table => new
            {
                TokenId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RetainUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_consumed_signature_tokens", x => x.TokenId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_consumed_signature_tokens_RetainUntil",
            table: "consumed_signature_tokens",
            column: "RetainUntil");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "consumed_signature_tokens");

        migrationBuilder.DropColumn(
            name: "SignatureManifestation",
            table: "tmf_document_revisions");

        migrationBuilder.DropColumn(
            name: "Signer",
            table: "tmf_document_revisions");

        migrationBuilder.DropColumn(
            name: "SigningTimestamp",
            table: "tmf_document_revisions");
    }
}
