using System;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Core.GxP.Persistence.Migrations;

[DbContext(typeof(CoreSignatureTokenDbContext))]
[Migration("20261209120000_AddCoreElectronicSignatureReceipts")]
public sealed partial class AddCoreElectronicSignatureReceipts
{
    /// <inheritdoc />
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
        modelBuilder
            .HasDefaultSchema("core")
            .HasAnnotation("ProductVersion", "11.0.0");

        modelBuilder.Entity("Cadence.Database.Signatures.ConsumedSignatureToken", b =>
        {
            b.Property<string>("TokenId")
                .HasMaxLength(128)
                .HasColumnType("character varying(128)");

            b.Property<DateTimeOffset>("ConsumedAt")
                .HasColumnType("timestamp with time zone");

            b.Property<DateTimeOffset>("RetainUntil")
                .HasColumnType("timestamp with time zone");

            b.HasKey("TokenId");

            b.HasIndex("RetainUntil");

            b.ToTable("consumed_signature_tokens", "core");
        });

        modelBuilder.Entity("Cadence.Core.GxP.Signatures.ElectronicSignatureReceiptRecord", b =>
        {
            b.Property<Guid>("SignatureId")
                .HasColumnType("uuid");

            b.Property<Guid>("TenantId")
                .HasColumnType("uuid")
                .HasColumnName("tenant_id");

            b.Property<string>("SignerId")
                .IsRequired()
                .HasMaxLength(256)
                .HasColumnType("character varying(256)");

            b.Property<string>("SignerDisplayName")
                .IsRequired()
                .HasMaxLength(256)
                .HasColumnType("character varying(256)");

            b.Property<string>("Intent")
                .IsRequired()
                .HasMaxLength(128)
                .HasColumnType("character varying(128)");

            b.Property<string>("TargetEntity")
                .IsRequired()
                .HasMaxLength(128)
                .HasColumnType("character varying(128)");

            b.Property<string>("TargetEntityKey")
                .IsRequired()
                .HasMaxLength(256)
                .HasColumnType("character varying(256)");

            b.Property<int>("TargetRevision")
                .HasColumnType("integer");

            b.Property<string>("RecordDigest")
                .IsRequired()
                .HasMaxLength(256)
                .HasColumnType("character varying(256)");

            b.Property<string>("ReasonForChange")
                .IsRequired()
                .HasMaxLength(2000)
                .HasColumnType("character varying(2000)");

            b.Property<string>("SignatureTokenId")
                .HasMaxLength(128)
                .HasColumnType("character varying(128)");

            b.Property<string>("KeyId")
                .IsRequired()
                .HasMaxLength(64)
                .HasColumnType("character varying(64)");

            b.Property<string>("SignatureHash")
                .IsRequired()
                .HasMaxLength(128)
                .HasColumnType("character varying(128)");

            b.Property<DateTimeOffset>("SignedAtUtc")
                .HasColumnType("timestamp with time zone");

            b.HasKey("SignatureId");

            b.HasIndex("TenantId");

            b.HasIndex("SignatureTokenId");

            b.HasIndex("TargetEntity", "TargetEntityKey");

            b.ToTable("electronic_signature_receipts", "core");
        });
    }
}
