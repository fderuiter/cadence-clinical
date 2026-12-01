using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class SafetySignalAlertConfiguration : IEntityTypeConfiguration<SafetySignalAlert>
{
    public void Configure(EntityTypeBuilder<SafetySignalAlert> builder)
    {
        builder.ToTable("safety_signal_alerts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DetectionRunId).HasMaxLength(36);
        builder.HasIndex(x => x.DetectionRunId);
        builder.Property(x => x.StudyId).HasMaxLength(255);
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.TargetDrug).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TargetDrug);
        builder.Property(x => x.MeddraTerm).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.MeddraTerm);
        builder.Property(x => x.TermLevel).HasMaxLength(50).IsRequired();
        builder.Property(x => x.MeddraSoc).HasMaxLength(255);
        builder.HasIndex(x => x.MeddraSoc);
        builder.Property(x => x.Severity).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Severity);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.TriageSummary).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.AssignedSafetyOfficer).HasMaxLength(255);
        builder.Property(x => x.ReviewDecision).HasMaxLength(100);
        builder.Property(x => x.ReviewJustification).HasMaxLength(2000);
        builder.Property(x => x.ClinicalSummary).HasMaxLength(4000);
        builder.Property(x => x.ReviewedBy).HasMaxLength(255);
        // Holds a whole signed GxPSigner manifest, which never fits varchar(255) (#5482, ADR-2519).
        builder.Property(x => x.EsignatureManifestId).HasColumnType("text");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
