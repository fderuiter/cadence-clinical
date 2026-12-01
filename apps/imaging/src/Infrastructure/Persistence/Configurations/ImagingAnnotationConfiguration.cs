using Cadence.Apps.Imaging.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Imaging.Infrastructure.Persistence.Configurations;

public class ImagingAnnotationConfiguration : IEntityTypeConfiguration<ImagingAnnotation>
{
    public void Configure(EntityTypeBuilder<ImagingAnnotation> builder)
    {
        builder.ToTable("imaging_caliper_annotations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyEnvelopeId).HasMaxLength(36);
        builder.HasIndex(x => x.StudyEnvelopeId);
        builder.Property(x => x.SeriesEnvelopeId).HasMaxLength(36);
        builder.HasIndex(x => x.SeriesEnvelopeId);
        builder.Property(x => x.SopInstanceUid).HasMaxLength(64);
        builder.HasIndex(x => x.SopInstanceUid);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.TimepointName).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.TimepointName);
        builder.Property(x => x.LesionId).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.LesionId);
        builder.Property(x => x.LesionType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.OrganSite).HasMaxLength(100).IsRequired();
        builder.Property(x => x.MeasurementCriteria).HasMaxLength(50).IsRequired();
        builder.Property(x => x.MeasurementType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.PointsJson).HasColumnType("jsonb");
        builder.Property(x => x.HounsfieldStatsJson).HasColumnType("jsonb");
        builder.Property(x => x.ReaderId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.ReaderId);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
