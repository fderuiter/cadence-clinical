using Cadence.Apps.Imaging.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Imaging.Infrastructure.Persistence.Configurations;

public class ImagingAdjudicationSessionConfiguration : IEntityTypeConfiguration<ImagingAdjudicationSession>
{
    public void Configure(EntityTypeBuilder<ImagingAdjudicationSession> builder)
    {
        builder.ToTable("imaging_adjudication_sessions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyEnvelopeId).HasMaxLength(36);
        builder.HasIndex(x => x.StudyEnvelopeId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.TimepointName).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.TimepointName);
        builder.Property(x => x.AssessmentCriteria).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Reader1Id).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.Reader1Id);
        builder.Property(x => x.Reader1Name).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Reader1Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Reader1AssessmentJson).HasColumnType("jsonb");
        builder.Property(x => x.Reader2Id).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.Reader2Id);
        builder.Property(x => x.Reader2Name).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Reader2Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Reader2AssessmentJson).HasColumnType("jsonb");
        builder.Property(x => x.AdjudicatorId).HasMaxLength(255);
        builder.HasIndex(x => x.AdjudicatorId);
        builder.Property(x => x.AdjudicatorName).HasMaxLength(255);
        builder.Property(x => x.AdjudicatorAssessmentJson).HasColumnType("jsonb");
        builder.Property(x => x.DiscordanceReasonsJson).HasColumnType("jsonb");
        builder.Property(x => x.WorkflowStatus).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.WorkflowStatus);
        builder.Property(x => x.FinalConsensusResponse).HasMaxLength(50);
        builder.Property(x => x.BindingReader).HasMaxLength(50);
        builder.Property(x => x.AdjudicationRationale).HasMaxLength(2000);
        builder.Property(x => x.ElectronicSignatureJson).HasColumnType("jsonb");
        builder.Property(x => x.LockedBy).HasMaxLength(255);
        builder.Property(x => x.SessionDigest).HasMaxLength(64).IsRequired();
        builder.Property(x => x.TenantId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TenantId);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
