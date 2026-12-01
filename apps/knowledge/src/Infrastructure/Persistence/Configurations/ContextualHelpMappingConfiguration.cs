using Cadence.Apps.Knowledge.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public class ContextualHelpMappingConfiguration : IEntityTypeConfiguration<ContextualHelpMapping>
{
    public void Configure(EntityTypeBuilder<ContextualHelpMapping> builder)
    {
        builder.ToTable("knowledge_contextual_help_mappings");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.RoutePattern).HasMaxLength(500).IsRequired();
        builder.HasIndex(x => x.RoutePattern);
        builder.Property(x => x.Persona).HasMaxLength(100);
        builder.HasIndex(x => x.Persona);
        builder.Property(x => x.ArticleId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.ArticleId);
        builder.Property(x => x.SectionAnchor).HasMaxLength(255);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
