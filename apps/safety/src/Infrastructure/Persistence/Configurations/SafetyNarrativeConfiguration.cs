using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class SafetyNarrativeConfiguration : IEntityTypeConfiguration<SafetyNarrative>
{
    public void Configure(EntityTypeBuilder<SafetyNarrative> builder)
    {
        builder.ToTable("safety_narratives");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.CaseId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.CaseId);
        builder.Property(x => x.SaeEventKey).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SaeEventKey);
        builder.Property(x => x.Title).HasMaxLength(500).IsRequired();
        builder.Property(x => x.SectionsJson).HasColumnType("jsonb");
        builder.Property(x => x.TimelineEventsJson).HasColumnType("jsonb");
        builder.Property(x => x.GroundedClaimsJson).HasColumnType("jsonb");
        builder.Property(x => x.ModelIdentifier).HasMaxLength(255).IsRequired();
        builder.Property(x => x.PromptHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ReviewStatus).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.ReviewStatus);
        builder.Property(x => x.ApprovedByUserId).HasMaxLength(255);
        // Holds a whole signed GxPSigner manifest, which never fits varchar(255) (#5482, ADR-2519).
        builder.Property(x => x.EsignatureManifestId).HasColumnType("text");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
