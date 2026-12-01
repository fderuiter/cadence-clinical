using Cadence.Apps.Imaging.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Imaging.Infrastructure.Persistence.Configurations;

public class ImagingSeriesEnvelopeConfiguration : IEntityTypeConfiguration<ImagingSeriesEnvelope>
{
    public void Configure(EntityTypeBuilder<ImagingSeriesEnvelope> builder)
    {
        builder.ToTable("imaging_series_envelopes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyEnvelopeId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.StudyEnvelopeId);
        builder.Property(x => x.SeriesInstanceUid).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.SeriesInstanceUid);
        builder.Property(x => x.Modality).HasMaxLength(20).IsRequired();
        builder.HasIndex(x => x.Modality);
        builder.Property(x => x.BodyPartExamined).HasMaxLength(100);
        builder.Property(x => x.SeriesDescription).HasMaxLength(500);
        builder.Property(x => x.ProtocolName).HasMaxLength(255);
        builder.Property(x => x.FrameOfReferenceUid).HasMaxLength(64);
    }
}
