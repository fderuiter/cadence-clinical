using Cadence.Apps.Econsent.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Econsent.Infrastructure.Persistence.Configurations;

public class ConsentTranslationConfiguration : IEntityTypeConfiguration<ConsentTranslation>
{
    public void Configure(EntityTypeBuilder<ConsentTranslation> builder)
    {
        builder.ToTable("consent_translations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.TranslationId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TranslationId);
        builder.Property(x => x.SourceId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SourceId);
        builder.Property(x => x.SourceType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.LanguageCode).HasMaxLength(10).IsRequired();
        builder.HasIndex(x => x.LanguageCode);
        builder.Property(x => x.TranslatedTitle).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
