using Cadence.Apps.Ctms.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class CtmsMonitoringVisitFindingConfiguration : IEntityTypeConfiguration<CtmsMonitoringVisitFinding>
{
    public void Configure(EntityTypeBuilder<CtmsMonitoringVisitFinding> builder)
    {
        builder.ToTable("ctms_monitoring_visit_findings");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.VisitId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.Text).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Severity).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ResolutionStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.OfflineSyncMarkers).HasColumnType("jsonb");
        builder.Property(x => x.SyncStatus).HasMaxLength(50);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasIndex(x => x.VisitId);
    }
}
