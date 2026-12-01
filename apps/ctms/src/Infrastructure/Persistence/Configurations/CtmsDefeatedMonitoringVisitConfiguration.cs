using Cadence.Apps.Ctms.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class CtmsDefeatedMonitoringVisitConfiguration : IEntityTypeConfiguration<CtmsDefeatedMonitoringVisit>
{
    public void Configure(EntityTypeBuilder<CtmsDefeatedMonitoringVisit> builder)
    {
        builder.ToTable("ctms_defeated_monitoring_visits");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.VisitId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.DeviceTimestamp).IsRequired();
        builder.Property(x => x.OfflineSyncMarkers).HasColumnType("jsonb");
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(100).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255);
        builder.Property(x => x.ReasonForChange).HasMaxLength(500);
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasIndex(x => x.VisitId);
    }
}
