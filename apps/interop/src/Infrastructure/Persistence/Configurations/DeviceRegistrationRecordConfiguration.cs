using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class DeviceRegistrationRecordConfiguration : IEntityTypeConfiguration<DeviceRegistrationRecord>
{
    public void Configure(EntityTypeBuilder<DeviceRegistrationRecord> builder)
    {
        builder.ToTable("device_registrations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.DeviceType).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.DeviceType);
        builder.Property(x => x.Vendor).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ModelName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UdiDi).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.UdiDi);
        builder.Property(x => x.UdiPiSerial).HasMaxLength(100);
        builder.Property(x => x.UdiPiLot).HasMaxLength(100);
        builder.Property(x => x.MacAddressMasked).HasMaxLength(50);
        builder.Property(x => x.DeviceTokenHash).HasMaxLength(ILookupHasher.HashLength).IsRequired();
        builder.HasIndex(x => x.DeviceTokenHash);
        builder.Property(x => x.FirmwareVersion).HasMaxLength(50);
        builder.Property(x => x.CalibrationStatus).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.IsActive);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
