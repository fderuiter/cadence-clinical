using Cadence.Apps.Quality.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Quality.Infrastructure.Persistence.Configurations;

public sealed class QualityRootCauseAnalysisConfiguration : IEntityTypeConfiguration<QualityRootCauseAnalysis>
{
    public void Configure(EntityTypeBuilder<QualityRootCauseAnalysis> builder)
    {
        builder.ToTable("quality_root_cause_analyses");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DeviationId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.Methodology).HasMaxLength(255).IsRequired();
        builder.Property(x => x.InvestigationDetails).IsRequired();
        builder.Property(x => x.RootCauseSummary).IsRequired();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasOne<QualityDeviation>()
            .WithMany()
            .HasForeignKey(x => x.DeviationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.DeviationId).IsUnique();
        builder.HasIndex(x => x.SiteId);
        builder.HasIndex(x => x.StudyId);
    }
}
