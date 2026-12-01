using Cadence.Apps.Knowledge.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public class KnowledgeArticleConfiguration : IEntityTypeConfiguration<KnowledgeArticle>
{
    public void Configure(EntityTypeBuilder<KnowledgeArticle> builder)
    {
        builder.ToTable("knowledge_articles");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.Slug).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Title).HasMaxLength(500).IsRequired();
        builder.Property(x => x.CategoryId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.CategoryId);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.VersionLabel).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CurrentPublishedVersionId).HasMaxLength(36);
        builder.HasIndex(x => x.CurrentPublishedVersionId);
        builder.Property(x => x.AuthorUserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.LastEditedBy).HasMaxLength(255);
        builder.Property(x => x.ApprovedBy).HasMaxLength(255);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
