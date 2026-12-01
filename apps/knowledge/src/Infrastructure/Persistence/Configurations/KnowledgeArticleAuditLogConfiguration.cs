using Cadence.Apps.Knowledge.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public class KnowledgeArticleAuditLogConfiguration : IEntityTypeConfiguration<KnowledgeArticleAuditLog>
{
    public void Configure(EntityTypeBuilder<KnowledgeArticleAuditLog> builder)
    {
        builder.ToTable("knowledge_article_audit_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.ArticleId).HasMaxLength(36);
        builder.HasIndex(x => x.ArticleId);
        builder.Property(x => x.Action).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.Action);
        builder.Property(x => x.PreviousStatus).HasMaxLength(50);
        builder.Property(x => x.NewStatus).HasMaxLength(50);
        builder.Property(x => x.Details).HasMaxLength(2000);
        builder.Property(x => x.PreviousDigest).HasMaxLength(128);
        builder.Property(x => x.Sha256Digest).HasMaxLength(128);
        builder.HasIndex(x => x.CreatedAt);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.CreatedBy);
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
