using Cadence.Apps.Etmf.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Etmf.Infrastructure.Persistence.Configurations;

public sealed class TmfDocumentConfiguration : IEntityTypeConfiguration<TmfDocument>
{
    public void Configure(EntityTypeBuilder<TmfDocument> builder)
    {
        builder.ToTable("tmf_documents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.IdempotencyKey).HasMaxLength(255);
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.Property(x => x.Zone).IsRequired();
        builder.Property(x => x.Section).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ArtifactType).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Filename).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Content).IsRequired();
        builder.Property(x => x.MimeType).HasMaxLength(100).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.TaxonomyVersion).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ArtifactCode).HasMaxLength(50).IsRequired();
        builder.Property(x => x.MetadataJson).HasColumnType("jsonb");
        builder.Property(x => x.DocumentOwnerId).HasMaxLength(255);
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
        builder.Property(x => x.ProtocolVersionTag).HasMaxLength(50);
        builder.Property(x => x.ProtocolVersionStatus).HasMaxLength(50);
        builder.Property(x => x.DocumentType).HasMaxLength(50);
        builder.Property(x => x.ApprovalStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.SignatureManifestation).HasColumnType("jsonb");
        builder.Property(x => x.Signer).HasMaxLength(255);
        builder.Property(x => x.IsRedacted).IsRequired();
        builder.Property(x => x.RedactionSourceId).HasMaxLength(36);
        builder.Property(x => x.RedactionManifestJson).HasColumnType("jsonb");
        builder.Property(x => x.CorrelationKey).HasMaxLength(255);
        builder.Property(x => x.ContentChecksum).HasMaxLength(64);
        builder.Property(x => x.SourceSystem).HasMaxLength(255);
        builder.Property(x => x.SyncStatus).HasMaxLength(50);
        builder.Property(x => x.ObjectKey).HasMaxLength(1000);

        builder.Ignore(x => x.TransitionSequence);
        builder.Ignore(x => x.Transitions);

        builder.HasIndex(x => x.ArtifactCode);
        builder.HasIndex(x => x.ArtifactType);
        builder.HasIndex(x => x.CorrelationKey);
        builder.HasIndex(x => x.DocumentOwnerId);
        builder.HasIndex(x => x.DocumentType);
        builder.HasIndex(x => x.ExpirationDate);
        builder.HasIndex(x => x.IdempotencyKey);
        builder.HasIndex(x => x.IssueDate);
        builder.HasIndex(x => x.RedactionSourceId);
        builder.HasIndex(x => x.SiteId);
        builder.HasIndex(x => x.StudyId);
        builder.HasIndex(x => x.Zone);
        builder.HasIndex(x => x.ObjectKey);
    }
}
