using System;

using Cadence.Apps.Execution.Domain.Devices;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class DeviceDeficiencyConfiguration : IEntityTypeConfiguration<DeviceDeficiency>
{
    public void Configure(EntityTypeBuilder<DeviceDeficiency> builder)
    {
        builder.ToTable("device_deficiencies");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudyId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.SubjectId).HasMaxLength(128);
        builder.Property(x => x.DeviceInventoryId).HasMaxLength(128);
        builder.Property(x => x.UdiDi).HasMaxLength(128).IsRequired();
        builder.Property(x => x.LotNumber).HasMaxLength(128).IsRequired();
        builder.Property(x => x.SerialNumber).HasMaxLength(128);
        builder.Property(x => x.DeviceName).HasMaxLength(256).IsRequired();
        builder.Property(x => x.DeficiencyType).HasMaxLength(64).IsRequired();
        builder.Property(x => x.DeficiencyDescription).HasMaxLength(4096).IsRequired();
        builder.Property(x => x.HealthImpact).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ActionTakenDevice).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ReturnTrackingNumber).HasMaxLength(128);
        builder.Property(x => x.QuarantineScope).HasMaxLength(64).IsRequired();
        builder.Property(x => x.SafetyCaseId).HasMaxLength(128);
        builder.Property(x => x.SafetyClassification).HasMaxLength(128);
        builder.Property(x => x.InvestigationStatus).HasMaxLength(64).IsRequired();

        builder.HasIndex(x => new { x.StudyId, x.SiteId });
        builder.HasIndex(x => x.SafetyCaseId);
    }
}
