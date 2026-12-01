using Cadence.Apps.Econsent.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Econsent.Infrastructure.Persistence.Configurations;

public class ComprehensionResultConfiguration : IEntityTypeConfiguration<ComprehensionResult>
{
    public void Configure(EntityTypeBuilder<ComprehensionResult> builder)
    {
        builder.ToTable("comprehension_results");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.TemplateId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TemplateId);
        builder.Property(x => x.SubjectPseudonym).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectPseudonym);
        builder.Property(x => x.QuestionsJson).HasColumnType("jsonb");
        builder.Property(x => x.ExpectedAnswersJson).HasColumnType("jsonb");
        builder.Property(x => x.ThresholdPolicyJson).HasColumnType("jsonb");
        builder.Property(x => x.SubmittedAnswersJson).HasColumnType("jsonb");
        builder.Property(x => x.Score).HasPrecision(5, 2);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
