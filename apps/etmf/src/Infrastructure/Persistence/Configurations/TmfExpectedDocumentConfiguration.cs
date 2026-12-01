using Cadence.Apps.Etmf.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Etmf.Infrastructure.Persistence.Configurations;

public sealed class TmfExpectedDocumentConfiguration : IEntityTypeConfiguration<TmfExpectedDocument>
{
    public void Configure(EntityTypeBuilder<TmfExpectedDocument> builder)
    {
        builder.ToTable("tmf_expected_documents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.Property(x => x.Milestone).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ArtifactType).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Section).HasMaxLength(255);
        builder.Property(x => x.MetadataJson).HasColumnType("jsonb");
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasIndex(x => x.ArtifactType);
        builder.HasIndex(x => x.Milestone);
        builder.HasIndex(x => x.SiteId);
        builder.HasIndex(x => x.StudyId);
    }
}
