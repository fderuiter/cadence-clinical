using Cadence.Apps.Econsent.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Econsent.Infrastructure.Persistence.Configurations;

public class ComprehensionCheckConfiguration : IEntityTypeConfiguration<ComprehensionCheck>
{
    public void Configure(EntityTypeBuilder<ComprehensionCheck> builder)
    {
        builder.ToTable("comprehension_checks");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.TemplateId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TemplateId);
        builder.Property(x => x.QuestionsJson).HasColumnType("jsonb");
        builder.Property(x => x.ExpectedAnswersJson).HasColumnType("jsonb");
        builder.Property(x => x.ThresholdPolicyJson).HasColumnType("jsonb");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
