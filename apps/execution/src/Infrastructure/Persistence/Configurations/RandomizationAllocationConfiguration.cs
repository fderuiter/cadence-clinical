using Cadence.Apps.Execution.Domain.Randomization;
using Cadence.Apps.Execution.Domain.Subjects;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

/// <summary>
/// <c>randomization_allocations</c> (#5607): one per participant (unique), and one per scheme stratum position.
/// </summary>
public sealed class RandomizationAllocationConfiguration : IEntityTypeConfiguration<RandomizationAllocation>
{
    public void Configure(EntityTypeBuilder<RandomizationAllocation> builder)
    {
        builder.ToTable("randomization_allocations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.StudyCode)
            .HasConversion(c => c.Value, v => new StudyCode(v))
            .HasMaxLength(255)
            .IsRequired();
        builder.Property(x => x.SiteCode).HasConversion(
            c => c.HasValue ? c.Value.Value : null,
            v => v == null ? (SiteCode?)null : new SiteCode(v));
        builder.Property(x => x.SubjectId).HasConversion(id => id.Value, v => new SubjectId(v));
        builder.Property(x => x.StratumKey).HasMaxLength(1024).IsRequired();
        builder.Property(x => x.StratificationFactorsJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ArmCiphertext).IsRequired();
        builder.Property(x => x.KitNumber).HasMaxLength(255);
        builder.Property(x => x.AllocatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasIndex(x => x.SubjectId).IsUnique();
        builder.HasIndex(x => new { x.SchemeId, x.StratumKey, x.Sequence }).IsUnique();
        builder.HasIndex(x => new { x.StudyCode, x.AllocatedAt });
        builder.HasOne<RandomizationScheme>().WithMany().HasForeignKey(x => x.SchemeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ClinicalSubject>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
    }
}
