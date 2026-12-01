using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class SubjectAssignmentConfiguration : IEntityTypeConfiguration<SubjectAssignment>
{
    public void Configure(EntityTypeBuilder<SubjectAssignment> builder)
    {
        builder.ToTable("subject_assignments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.InstrumentId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.InstrumentId);
        builder.Property(x => x.RecurrencePattern).HasMaxLength(50);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
