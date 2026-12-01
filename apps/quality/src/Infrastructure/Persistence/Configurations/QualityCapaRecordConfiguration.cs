using Cadence.Apps.Quality.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Quality.Infrastructure.Persistence.Configurations;

public sealed class QualityCapaRecordConfiguration : IEntityTypeConfiguration<QualityCapaRecord>
{
    public void Configure(EntityTypeBuilder<QualityCapaRecord> builder)
    {
        builder.ToTable("quality_capa_records");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DeviationId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.RcaId).HasMaxLength(36);
        builder.Property(x => x.CapaType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ActionPlan).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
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

        builder.HasOne<QualityRootCauseAnalysis>()
            .WithMany()
            .HasForeignKey(x => x.RcaId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => x.DeviationId);
        builder.HasIndex(x => x.RcaId);
        builder.HasIndex(x => x.SiteId);
        builder.HasIndex(x => x.StudyId);
    }
}
