using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class SafetySignalDetectionRunConfiguration : IEntityTypeConfiguration<SafetySignalDetectionRun>
{
    public void Configure(EntityTypeBuilder<SafetySignalDetectionRun> builder)
    {
        builder.ToTable("safety_signal_detection_runs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255);
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.TargetDrug).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TargetDrug);
        builder.Property(x => x.BenchmarkDataset).HasMaxLength(100).IsRequired();
        builder.Property(x => x.SummaryMetricsJson).HasColumnType("jsonb");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
