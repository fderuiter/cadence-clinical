using Cadence.Apps.Imaging.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Imaging.Infrastructure.Persistence.Configurations;

public class ImagingInstanceEnvelopeConfiguration : IEntityTypeConfiguration<ImagingInstanceEnvelope>
{
    public void Configure(EntityTypeBuilder<ImagingInstanceEnvelope> builder)
    {
        builder.ToTable("imaging_instance_envelopes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.SeriesEnvelopeId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.SeriesEnvelopeId);
        builder.Property(x => x.SopInstanceUid).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.SopInstanceUid).IsUnique();
        builder.Property(x => x.SopClassUid).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.SopClassUid);
        builder.Property(x => x.PixelSpacingJson).HasColumnType("jsonb");
        builder.Property(x => x.ObjectKey).HasMaxLength(1000).IsRequired();
        builder.HasIndex(x => x.ObjectKey).IsUnique();
        builder.Property(x => x.ChecksumSha256).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.ChecksumSha256);
        builder.Property(x => x.CertificateId).HasMaxLength(36);
        builder.HasIndex(x => x.CertificateId);
    }
}
