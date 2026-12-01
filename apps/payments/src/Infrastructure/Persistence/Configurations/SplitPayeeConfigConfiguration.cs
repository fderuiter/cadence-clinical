using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class SplitPayeeConfigConfiguration : IEntityTypeConfiguration<SplitPayeeConfig>
{
    public void Configure(EntityTypeBuilder<SplitPayeeConfig> builder)
    {
        builder.ToTable("payments_split_payees");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.ContractId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.ContractId);
        builder.Property(x => x.PayeeId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.PayeeName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.PayeeRole).HasMaxLength(50).IsRequired();
        builder.Property(x => x.AllocationPercentage).HasColumnType("numeric(18,4)");
        builder.Property(x => x.BankAccountReference).HasMaxLength(100);
        builder.Property(x => x.TaxIdentifier).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
