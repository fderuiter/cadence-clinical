using Cadence.Apps.Knowledge.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public class ProtocolKnowledgeChunkConfiguration : IEntityTypeConfiguration<ProtocolKnowledgeChunk>
{
    public void Configure(EntityTypeBuilder<ProtocolKnowledgeChunk> builder)
    {
        builder.ToTable("protocol_knowledge_chunks");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DocumentId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.DocumentId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.ProtocolVersion).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.ProtocolVersion);
        builder.Property(x => x.DocumentType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.SectionNumber).HasMaxLength(50);
        builder.Property(x => x.SectionTitle).HasMaxLength(500).IsRequired();
        builder.HasIndex(x => x.PageNumber);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
