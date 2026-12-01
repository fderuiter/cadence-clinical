using Cadence.Apps.Imaging.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Imaging.Infrastructure.Persistence.Configurations;

public class ImagingStudyEnvelopeConfiguration : IEntityTypeConfiguration<ImagingStudyEnvelope>
{
    public void Configure(EntityTypeBuilder<ImagingStudyEnvelope> builder)
    {
        builder.ToTable("imaging_study_envelopes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyInstanceUid).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.StudyInstanceUid).IsUnique();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.ModalitiesJson).HasColumnType("jsonb");
        builder.Property(x => x.StudyDate).HasMaxLength(8);
        builder.Property(x => x.StudyDescription).HasMaxLength(500);
        builder.Property(x => x.StoragePrefix).HasMaxLength(1000);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.AdjudicationStatus).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.AdjudicationStatus);
        builder.Property(x => x.TenantId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TenantId);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.CreatedBy);
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
