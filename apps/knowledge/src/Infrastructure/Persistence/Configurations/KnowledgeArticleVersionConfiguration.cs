using Cadence.Apps.Knowledge.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public class KnowledgeArticleVersionConfiguration : IEntityTypeConfiguration<KnowledgeArticleVersion>
{
    public void Configure(EntityTypeBuilder<KnowledgeArticleVersion> builder)
    {
        builder.ToTable("knowledge_article_versions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.ArticleId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.ArticleId);
        builder.HasIndex(x => x.VersionIndex);
        builder.HasIndex(x => new { x.ArticleId, x.VersionIndex }).IsUnique();
        builder.HasOne<KnowledgeArticle>()
            .WithMany()
            .HasForeignKey(x => x.ArticleId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.VersionLabel).HasMaxLength(50).IsRequired();
        builder.Property(x => x.StatusAtSnapshot).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
