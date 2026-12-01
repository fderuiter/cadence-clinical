using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class SaeReconciliationJobConfiguration : IEntityTypeConfiguration<SaeReconciliationJob>
{
    public void Configure(EntityTypeBuilder<SaeReconciliationJob> builder)
    {
        builder.ToTable("sae_reconciliation_jobs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.RunId).HasMaxLength(36);
        builder.HasIndex(x => x.RunId);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
