using System;

using Cadence.Apps.Execution.Domain.Devices;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class DeviceQuarantineRecordConfiguration : IEntityTypeConfiguration<DeviceQuarantineRecord>
{
    public void Configure(EntityTypeBuilder<DeviceQuarantineRecord> builder)
    {
        builder.ToTable("device_quarantine_records");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudyId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.DeficiencyId).HasMaxLength(128);
        builder.Property(x => x.DeviceInventoryId).HasMaxLength(128);
        builder.Property(x => x.Scope).HasMaxLength(64).IsRequired();
        builder.Property(x => x.LotNumber).HasMaxLength(128);
        builder.Property(x => x.SerialNumber).HasMaxLength(128);
        builder.Property(x => x.Reason).HasMaxLength(2048).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(64).IsRequired();
        builder.Property(x => x.QuarantinedBy).HasMaxLength(128).IsRequired();
        builder.Property(x => x.ReleasedBy).HasMaxLength(128);
        builder.Property(x => x.ReleaseJustification).HasMaxLength(2048);

        builder.HasIndex(x => new { x.StudyId, x.Status });
        builder.HasIndex(x => x.DeviceInventoryId);
    }
}
