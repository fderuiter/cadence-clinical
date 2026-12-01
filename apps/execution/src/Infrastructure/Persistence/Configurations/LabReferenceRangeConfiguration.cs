using Cadence.Apps.Execution.Domain.Observations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity configuration for <see cref="LabReferenceRange"/> table.
/// @req:PRD-SYS-121
/// </summary>
public sealed class LabReferenceRangeConfiguration : IEntityTypeConfiguration<LabReferenceRange>
{
    public void Configure(EntityTypeBuilder<LabReferenceRange> builder)
    {
        builder.ToTable("lab_reference_ranges");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudyId)
            .HasMaxLength(255)
            .IsRequired();

        builder.Property(x => x.TestCode)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(x => x.TestName)
            .HasMaxLength(500)
            .IsRequired();

        builder.Property(x => x.Source)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.SiteId)
            .HasMaxLength(255);

        builder.Property(x => x.Unit)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(x => x.NormalizedUnit)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(x => x.SexApplicability)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.LoincCode)
            .HasMaxLength(100);

        builder.Property(x => x.CreatedBy)
            .HasMaxLength(255)
            .IsRequired();

        builder.Property(x => x.ReasonForChange)
            .HasMaxLength(2000)
            .IsRequired();

        builder.HasIndex(x => new { x.StudyId, x.TestCode, x.Source, x.SiteId, x.IsActive });
        builder.HasIndex(x => new { x.StudyId, x.IsActive });
    }
}
