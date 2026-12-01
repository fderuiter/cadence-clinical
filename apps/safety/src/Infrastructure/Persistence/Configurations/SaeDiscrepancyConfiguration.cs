using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class SaeDiscrepancyConfiguration : IEntityTypeConfiguration<SaeDiscrepancy>
{
    public void Configure(EntityTypeBuilder<SaeDiscrepancy> builder)
    {
        builder.ToTable("sae_discrepancies");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.RunId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.RunId);
        builder.Property(x => x.Source).HasMaxLength(100).IsRequired();
        builder.Property(x => x.CaseEventKey).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.CaseEventKey);
        builder.Property(x => x.FieldName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ExpectedValue).HasMaxLength(1000);
        builder.Property(x => x.ActualValue).HasMaxLength(1000);
        builder.Property(x => x.MeddraVersion).HasMaxLength(50);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
