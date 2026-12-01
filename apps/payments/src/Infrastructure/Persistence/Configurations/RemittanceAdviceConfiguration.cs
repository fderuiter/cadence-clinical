using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class RemittanceAdviceConfiguration : IEntityTypeConfiguration<RemittanceAdvice>
{
    public void Configure(EntityTypeBuilder<RemittanceAdvice> builder)
    {
        builder.ToTable("payments_remittance_advices");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.RemittanceNumber).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.RemittanceNumber).IsUnique();
        builder.Property(x => x.InvoiceId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.InvoiceId).IsUnique();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.GrossAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.OverheadAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.HoldbackAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.NetAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.PdfSha256Hash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.SignedBy).HasMaxLength(255);
        builder.Property(x => x.SignerRole).HasMaxLength(100);
        builder.Property(x => x.SignatureManifestJson).HasColumnType("jsonb");
        builder.Property(x => x.DispatchedTo).HasMaxLength(255);
        builder.Property(x => x.DispatchStatus).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.DispatchStatus);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
