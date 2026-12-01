using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class SensorDailySummaryRecordConfiguration : IEntityTypeConfiguration<SensorDailySummaryRecord>
{
    public void Configure(EntityTypeBuilder<SensorDailySummaryRecord> builder)
    {
        builder.ToTable("sensor_daily_summaries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.HasIndex(x => x.SummaryDate);
        builder.Property(x => x.DeviceType).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.DeviceType);
        builder.Property(x => x.DeviceTokenHash).HasMaxLength(ILookupHasher.HashLength).IsRequired();
        builder.HasIndex(x => x.DeviceTokenHash);
        builder.Property(x => x.SummaryManifestJson).HasColumnType("jsonb");
        builder.Property(x => x.LakehouseRecordId).HasMaxLength(255);
        builder.HasIndex(x => x.LakehouseRecordId);
        builder.Property(x => x.Sha256Hash).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.Sha256Hash);
    }
}
