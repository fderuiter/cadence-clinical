using Cadence.Apps.Execution.Domain.Supply;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class IpKitInventoryItemConfiguration : IEntityTypeConfiguration<IpKitInventoryItem>
{
    public void Configure(EntityTypeBuilder<IpKitInventoryItem> builder)
    {
        builder.ToTable("ip_kit_inventory_items");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.KitNumber).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.LotNumber).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(100).IsRequired();
        builder.Property(x => x.DispositionReason).HasMaxLength(255);
        builder.Property(x => x.LastReconciledBatchId).HasMaxLength(255);
        builder.Property(x => x.LastReconciledBy).HasMaxLength(255);
        builder.Property(x => x.AssignedSubjectCode).HasMaxLength(255);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasIndex(x => new { x.StudyId, x.SiteId, x.KitNumber }).IsUnique();
        builder.HasIndex(x => x.AssignedRandomizationId).IsUnique().HasFilter("\"AssignedRandomizationId\" IS NOT NULL");
    }
}
