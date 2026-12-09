using System;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Core.GxP.Persistence.Migrations;

[DbContext(typeof(CoreSignatureTokenDbContext))]
[Migration("20261209000000_InitialCoreSignatureTokens")]
public sealed partial class InitialCoreSignatureTokens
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
    }
}
