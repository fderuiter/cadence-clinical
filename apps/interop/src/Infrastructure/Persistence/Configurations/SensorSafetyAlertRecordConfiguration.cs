using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class SensorSafetyAlertRecordConfiguration : IEntityTypeConfiguration<SensorSafetyAlertRecord>
{
    public void Configure(EntityTypeBuilder<SensorSafetyAlertRecord> builder)
    {
        builder.ToTable("sensor_safety_alerts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.AlertId).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.AlertId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.DeviceType).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.DeviceType);
        builder.Property(x => x.DeviceTokenHash).HasMaxLength(ILookupHasher.HashLength).IsRequired();
        builder.HasIndex(x => x.DeviceTokenHash);
        builder.Property(x => x.AlertType).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.AlertType);
        builder.Property(x => x.Severity).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Severity);
        builder.Property(x => x.ParameterName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Unit).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.TriggeredAt);
        builder.HasIndex(x => x.IsAcknowledged);
        builder.Property(x => x.AcknowledgedBy).HasMaxLength(255);
        builder.Property(x => x.AcknowledgmentNotes).HasMaxLength(1000);
        builder.Property(x => x.AuditSignature).HasMaxLength(255);
    }
}
