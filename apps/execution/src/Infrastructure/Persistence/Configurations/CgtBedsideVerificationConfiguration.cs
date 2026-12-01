using Cadence.Apps.Execution.Domain.Cgt;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class CgtBedsideVerificationConfiguration : IEntityTypeConfiguration<CgtBedsideVerification>
{
    public void Configure(EntityTypeBuilder<CgtBedsideVerification> builder)
    {
        builder.ToTable("cgt_bedside_verifications");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Din).HasMaxLength(255).IsRequired();
        builder.Property(x => x.BatchId).HasMaxLength(255);
        builder.Property(x => x.PatientWristbandId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.PrimaryVerifierId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.PrimaryVerifierName).HasMaxLength(255);
        builder.Property(x => x.PrimaryVerifierRole).HasMaxLength(128);
        builder.Property(x => x.PrimarySignatureToken).HasMaxLength(512).IsRequired();
        builder.Property(x => x.SecondaryVerifierId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SecondaryVerifierName).HasMaxLength(255);
        builder.Property(x => x.SecondaryVerifierRole).HasMaxLength(128);
        builder.Property(x => x.SecondarySignatureToken).HasMaxLength(512).IsRequired();
        builder.Property(x => x.UnlockToken).HasMaxLength(512).IsRequired();

        builder.HasIndex(x => new { x.StudyId, x.SubjectId });
        builder.HasIndex(x => x.UnlockToken);
    }
}
