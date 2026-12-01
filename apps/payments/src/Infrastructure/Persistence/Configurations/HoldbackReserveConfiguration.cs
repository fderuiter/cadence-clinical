using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class HoldbackReserveConfiguration : IEntityTypeConfiguration<HoldbackReserve>
{
    public void Configure(EntityTypeBuilder<HoldbackReserve> builder)
    {
        builder.ToTable("payments_holdback_reserves");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.ContractId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.ContractId);
        builder.Property(x => x.PayableId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.PayableId).IsUnique();
        builder.Property(x => x.HoldbackAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.ReleaseAuthorizedBy).HasMaxLength(255);
        builder.Property(x => x.DmSignoffBy).HasMaxLength(255);
        builder.Property(x => x.QualitySignoffBy).HasMaxLength(255);
        builder.Property(x => x.ReleaseNotes).HasMaxLength(1000);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
