using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class SafetyCaseIcsrConfiguration : IEntityTypeConfiguration<SafetyCaseIcsr>
{
    public void Configure(EntityTypeBuilder<SafetyCaseIcsr> builder)
    {
        builder.ToTable("safety_cases");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.WorldwideUniqueCaseId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.WorldwideUniqueCaseId);
        builder.Property(x => x.PatientId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.PatientId);
        builder.Property(x => x.CaseDataJson).HasColumnType("jsonb");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
