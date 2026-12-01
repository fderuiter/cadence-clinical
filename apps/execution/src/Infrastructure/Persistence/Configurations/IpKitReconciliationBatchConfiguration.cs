using Cadence.Apps.Execution.Domain.Supply;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class IpKitReconciliationBatchConfiguration : IEntityTypeConfiguration<IpKitReconciliationBatch>
{
    public void Configure(EntityTypeBuilder<IpKitReconciliationBatch> builder)
    {
        builder.ToTable("ip_kit_reconciliation_batches");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.BatchNumber).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ProcessedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.CertificateId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(2000);
        builder.Property(x => x.ItemsJson).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasIndex(x => x.BatchNumber).IsUnique();
    }
}
