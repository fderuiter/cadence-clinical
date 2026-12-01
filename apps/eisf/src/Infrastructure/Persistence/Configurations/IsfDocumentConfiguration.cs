using Cadence.Apps.Eisf.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Eisf.Infrastructure.Persistence.Configurations;

public class IsfDocumentConfiguration : IEntityTypeConfiguration<IsfDocument>
{
    public void Configure(EntityTypeBuilder<IsfDocument> builder)
    {
        builder.ToTable("isf_documents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.BinderClassification).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.BinderClassification);
        builder.Property(x => x.Filename).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ObjectKey).HasMaxLength(500);
        builder.HasIndex(x => x.ObjectKey);
        builder.Property(x => x.MimeType).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.IssueDate);
        builder.HasIndex(x => x.ExpirationDate);
        builder.Property(x => x.DocumentOwnerId).HasMaxLength(255);
        builder.HasIndex(x => x.DocumentOwnerId);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.MetadataJson).HasColumnType("jsonb");
        builder.Property(x => x.CorrelationKey).HasMaxLength(255);
        builder.HasIndex(x => x.CorrelationKey);
        builder.Property(x => x.ContentChecksum).HasMaxLength(64);
        builder.Property(x => x.SyncStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.SourceSystem).HasMaxLength(100).IsRequired();
    }
}
