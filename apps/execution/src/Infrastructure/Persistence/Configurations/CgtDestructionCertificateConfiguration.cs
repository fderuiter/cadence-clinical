using Cadence.Apps.Execution.Domain.Cgt;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class CgtDestructionCertificateConfiguration : IEntityTypeConfiguration<CgtDestructionCertificate>
{
    public void Configure(EntityTypeBuilder<CgtDestructionCertificate> builder)
    {
        builder.ToTable("cgt_destruction_certificates");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.CertificateNumber).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SubjectId).HasMaxLength(255);
        builder.Property(x => x.Din).HasMaxLength(255);
        builder.Property(x => x.LotNumber).HasMaxLength(255).IsRequired();
        builder.Property(x => x.UnitOfMeasure).HasMaxLength(64).IsRequired();
        builder.Property(x => x.DestructionReason).HasMaxLength(512).IsRequired();
        builder.Property(x => x.DestructionMethod).HasMaxLength(255).IsRequired();
        builder.Property(x => x.DestructionFacility).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Witness1Id).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Witness1Name).HasMaxLength(255);
        builder.Property(x => x.Witness1Role).HasMaxLength(128);
        builder.Property(x => x.Witness1SignatureToken).HasMaxLength(512).IsRequired();
        builder.Property(x => x.Witness2Id).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Witness2Name).HasMaxLength(255);
        builder.Property(x => x.Witness2Role).HasMaxLength(128);
        builder.Property(x => x.Witness2SignatureToken).HasMaxLength(512).IsRequired();
        builder.Property(x => x.CryptographicSeal).HasMaxLength(512).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(64).IsRequired();

        builder.HasIndex(x => x.CertificateNumber).IsUnique();
        builder.HasIndex(x => x.StudyId);
    }
}
