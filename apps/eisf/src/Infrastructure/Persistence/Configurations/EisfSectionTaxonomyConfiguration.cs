using Cadence.Apps.Eisf.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Eisf.Infrastructure.Persistence.Configurations;

public class EisfSectionTaxonomyConfiguration : IEntityTypeConfiguration<EisfSectionTaxonomy>
{
    public void Configure(EntityTypeBuilder<EisfSectionTaxonomy> builder)
    {
        builder.ToTable("eisf_section_taxonomies");
        builder.HasKey(x => x.SectionCode);
        builder.Property(x => x.SectionCode).HasMaxLength(50);
        builder.Property(x => x.SectionNumber).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.SectionNumber);
        builder.Property(x => x.Title).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(1000).IsRequired();
    }
}
