using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class BudgetContractConfiguration : IEntityTypeConfiguration<BudgetContract>
{
    public void Configure(EntityTypeBuilder<BudgetContract> builder)
    {
        builder.ToTable("payments_budget_contracts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.ContractName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.TierLevel).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.TotalBudget).HasColumnType("numeric(18,4)");
        builder.Property(x => x.OverheadPercentage).HasColumnType("numeric(18,4)");
        builder.Property(x => x.WithholdingPercentage).HasColumnType("numeric(18,4)");
        builder.Property(x => x.EffectiveDate).HasMaxLength(50);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
