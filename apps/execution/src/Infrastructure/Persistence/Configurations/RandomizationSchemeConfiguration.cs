using Cadence.Apps.Execution.Domain.Randomization;
using Cadence.Apps.Execution.Domain.Subjects;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

/// <summary>
/// <c>randomization_schemes</c> (#5607): one row per version, unique per study and version; at most one approved
/// version per study (partial unique index).
/// </summary>
public sealed class RandomizationSchemeConfiguration : IEntityTypeConfiguration<RandomizationScheme>
{
    public void Configure(EntityTypeBuilder<RandomizationScheme> builder)
    {
        builder.ToTable("randomization_schemes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.StudyCode)
            .HasConversion(c => c.Value, v => new StudyCode(v))
            .HasMaxLength(255)
            .IsRequired();
        builder.Property(x => x.Method).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.ArmsJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.StratificationFactorsJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.BlockSizesJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ConfigurationHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.DraftedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ApprovedBy).HasMaxLength(255);
        builder.Property(x => x.ApprovalReason).HasMaxLength(1000);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasIndex(x => new { x.StudyCode, x.Version }).IsUnique();
        builder.HasIndex(x => x.StudyCode)
            .IsUnique()
            .HasFilter("\"Status\" = 'Approved'")
            .HasDatabaseName("IX_randomization_schemes_StudyCode_Approved");
    }
}
