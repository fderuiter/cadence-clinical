using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class SensorTelemetryStreamRecordConfiguration : IEntityTypeConfiguration<SensorTelemetryStreamRecord>
{
    public void Configure(EntityTypeBuilder<SensorTelemetryStreamRecord> builder)
    {
        builder.ToTable("sensor_telemetry_streams");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.DeviceTokenHash).HasMaxLength(ILookupHasher.HashLength).IsRequired();
        builder.HasIndex(x => x.DeviceTokenHash);
        builder.Property(x => x.DeviceType).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.DeviceType);
        builder.Property(x => x.BatchId).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.BatchId);
        builder.HasIndex(x => x.ReceivedAt);
        builder.Property(x => x.OmhPayloadJson).HasColumnType("jsonb");
        builder.Property(x => x.FhirObservationsJson).HasColumnType("jsonb");
        builder.Property(x => x.RawDataHash).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.RawDataHash);
        builder.Property(x => x.FeedLakehouseRecordIdsJson).HasColumnType("jsonb");
    }
}
