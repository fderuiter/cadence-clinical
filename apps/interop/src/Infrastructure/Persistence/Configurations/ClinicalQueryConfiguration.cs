using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class ClinicalQueryConfiguration : IEntityTypeConfiguration<ClinicalQuery>
{
    public void Configure(EntityTypeBuilder<ClinicalQuery> builder)
    {
        builder.ToTable("clinical_queries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.VisitId).HasMaxLength(255);
        builder.Property(x => x.Domain).HasMaxLength(50);
        builder.Property(x => x.TestCode).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.TestCode);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Explanation).HasMaxLength(1000);
    }
}
