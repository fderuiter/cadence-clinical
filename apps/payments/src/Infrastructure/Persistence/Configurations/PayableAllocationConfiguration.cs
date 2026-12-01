using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class PayableAllocationConfiguration : IEntityTypeConfiguration<PayableAllocation>
{
    public void Configure(EntityTypeBuilder<PayableAllocation> builder)
    {
        builder.ToTable("payments_payable_allocations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.PayableId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.PayableId);
        builder.Property(x => x.PayeeId).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.PayeeId);
        builder.Property(x => x.PayeeName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.PayeeRole).HasMaxLength(50).IsRequired();
        builder.Property(x => x.AllocationPercentage).HasColumnType("numeric(18,4)");
        builder.Property(x => x.GrossShare).HasColumnType("numeric(18,4)");
        builder.Property(x => x.WithholdingShare).HasColumnType("numeric(18,4)");
        builder.Property(x => x.NetShare).HasColumnType("numeric(18,4)");
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
