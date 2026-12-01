using System;

using Cadence.Apps.Execution.Domain.Devices;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class DeviceInventoryItemConfiguration : IEntityTypeConfiguration<DeviceInventoryItem>
{
    public void Configure(EntityTypeBuilder<DeviceInventoryItem> builder)
    {
        builder.ToTable("device_inventory_items");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudyId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.DeviceIdentifier).HasMaxLength(256).IsRequired();
        builder.Property(x => x.BrandName).HasMaxLength(256).IsRequired();
        builder.Property(x => x.DeviceModel).HasMaxLength(128);
        builder.Property(x => x.DeviceType).HasMaxLength(64).IsRequired();
        builder.Property(x => x.DeviceClassification).HasMaxLength(64).IsRequired();
        builder.Property(x => x.UdiDi).HasMaxLength(128).IsRequired();
        builder.Property(x => x.UdiPi).HasMaxLength(256);
        builder.Property(x => x.UdiCarrierFormat).HasMaxLength(64).IsRequired();
        builder.Property(x => x.LotNumber).HasMaxLength(128).IsRequired();
        builder.Property(x => x.SerialNumber).HasMaxLength(128);
        builder.Property(x => x.SoftwareVersion).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64).IsRequired();
        builder.Property(x => x.AllocatedSubjectId).HasMaxLength(128);
        builder.Property(x => x.DispensedBy).HasMaxLength(128);
        builder.Property(x => x.QuarantinedBy).HasMaxLength(128);

        builder.HasIndex(x => new { x.StudyId, x.SiteId });
        builder.HasIndex(x => new { x.StudyId, x.Status });
        builder.HasIndex(x => new { x.UdiDi, x.LotNumber });
        builder.HasIndex(x => x.SerialNumber);
    }
}
