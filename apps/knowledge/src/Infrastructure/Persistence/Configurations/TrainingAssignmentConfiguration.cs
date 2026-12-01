using Cadence.Apps.Knowledge.Domain;
using Cadence.Kernel.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public sealed class TrainingAssignmentConfiguration : IEntityTypeConfiguration<TrainingAssignment>
{
    public void Configure(EntityTypeBuilder<TrainingAssignment> builder)
    {
        builder.ToTable("TrainingAssignments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.StudyId)
            .HasConversion(v => v.Value, raw => new KernelStudyCode(raw))
            .IsRequired();
        builder.Property(x => x.SiteId)
            .HasConversion(v => v.Value, raw => new KernelSiteCode(raw))
            .IsRequired();
        builder.Property(x => x.EtmfDocumentId).HasMaxLength(128);
        builder.Property(x => x.KernelArtifactVersionRef).HasMaxLength(128);
        builder.Property(x => x.KernelQualificationRef).HasMaxLength(128);
    }
}
