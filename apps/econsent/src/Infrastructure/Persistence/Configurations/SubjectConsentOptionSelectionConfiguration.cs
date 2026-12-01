using Cadence.Apps.Econsent.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Econsent.Infrastructure.Persistence.Configurations;

public class SubjectConsentOptionSelectionConfiguration : IEntityTypeConfiguration<SubjectConsentOptionSelection>
{
    public void Configure(EntityTypeBuilder<SubjectConsentOptionSelection> builder)
    {
        builder.ToTable("subject_consent_option_selections");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.ConsentId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.ConsentId);
        builder.Property(x => x.SubjectPseudonym).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectPseudonym);
        builder.Property(x => x.OptionCode).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.OptionCode);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
