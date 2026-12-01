using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class PeriodicSafetyReportRecordConfiguration : IEntityTypeConfiguration<PeriodicSafetyReportRecord>
{
    public void Configure(EntityTypeBuilder<PeriodicSafetyReportRecord> builder)
    {
        builder.ToTable("periodic_safety_reports");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.ReportType).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.ReportType);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.CompoundName).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.CompoundName);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.ReportPayloadJson).HasColumnType("jsonb");
        builder.Property(x => x.ApprovedByUserId).HasMaxLength(255);
        // Holds the whole signed GxPSigner manifest, far longer than 255 characters (#5462, ADR-2519).
        builder.Property(x => x.EsignatureManifestId).HasColumnType("text");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
