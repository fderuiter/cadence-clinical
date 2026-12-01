using Cadence.Apps.Knowledge.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public sealed class TrainingCertificateConfiguration : IEntityTypeConfiguration<TrainingCertificate>
{
    public void Configure(EntityTypeBuilder<TrainingCertificate> builder)
    {
        builder.ToTable("TrainingCertificates");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.EtmfDocumentId).HasMaxLength(128);
        builder.Property(x => x.KernelArtifactVersionRef).HasMaxLength(128);
        builder.Property(x => x.KernelQualificationRef).HasMaxLength(128);
    }
}
