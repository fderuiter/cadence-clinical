using Cadence.Apps.Imaging.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Imaging.Infrastructure.Persistence.Configurations;

public class TumorResponseAssessmentConfiguration : IEntityTypeConfiguration<TumorResponseAssessment>
{
    public void Configure(EntityTypeBuilder<TumorResponseAssessment> builder)
    {
        builder.ToTable("imaging_tumor_response_assessments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.TimepointName).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.TimepointName);
        builder.Property(x => x.AssessmentCriteria).HasMaxLength(50).IsRequired();
        builder.Property(x => x.TargetResponse).HasMaxLength(50).IsRequired();
        builder.Property(x => x.NonTargetStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.OverallResponse).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.OverallResponse);
        builder.Property(x => x.LockedBy).HasMaxLength(255);
        builder.Property(x => x.ReaderId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.ReaderId);
        builder.Property(x => x.ManifestSha256).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Signature).HasMaxLength(255).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
