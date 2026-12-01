using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class PeriodicSafetyReportRevisionConfiguration : IEntityTypeConfiguration<PeriodicSafetyReportRevision>
{
    public void Configure(EntityTypeBuilder<PeriodicSafetyReportRevision> builder)
    {
        builder.ToTable("periodic_safety_report_revisions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.ReportId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.RevisionNumber).IsRequired();
        builder.HasIndex(x => new { x.ReportId, x.RevisionNumber }).IsUnique();
        builder.HasOne<PeriodicSafetyReportRecord>()
            .WithMany()
            .HasForeignKey(x => x.ReportId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ReportPayloadJson).HasColumnType("jsonb");
        builder.Property(x => x.ApprovedByUserId).HasMaxLength(255);
        builder.Property(x => x.EsignatureManifestId).HasColumnType("text");
        builder.Property(x => x.RecordedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
