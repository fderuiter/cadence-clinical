using Cadence.Apps.Imaging.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Imaging.Infrastructure.Persistence.Configurations;

public class DeidentificationCertificateConfiguration : IEntityTypeConfiguration<DeidentificationCertificate>
{
    public void Configure(EntityTypeBuilder<DeidentificationCertificate> builder)
    {
        builder.ToTable("imaging_deid_certificates");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyEnvelopeId).HasMaxLength(36);
        builder.HasIndex(x => x.StudyEnvelopeId);
        builder.Property(x => x.SourceSha256).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.SourceSha256);
        builder.Property(x => x.TargetSha256).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.TargetSha256);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.OriginalStudyInstanceUidHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.OriginalSopInstanceUidHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.AnonymizedStudyInstanceUid).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.AnonymizedStudyInstanceUid);
        builder.Property(x => x.AnonymizedSopInstanceUid).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.AnonymizedSopInstanceUid);
        builder.Property(x => x.ScrubbedTagsJson).HasColumnType("jsonb");
        builder.Property(x => x.PixelMasksJson).HasColumnType("jsonb");
        builder.Property(x => x.OperatorIdentity).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Timestamp).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Signature).HasMaxLength(255).IsRequired();
    }
}
