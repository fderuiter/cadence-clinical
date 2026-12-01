using Cadence.Apps.Safety.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Safety.Infrastructure.Persistence.Configurations;

public class IcsrReportingEvaluationConfiguration : IEntityTypeConfiguration<IcsrReportingEvaluation>
{
    public void Configure(EntityTypeBuilder<IcsrReportingEvaluation> builder)
    {
        builder.ToTable("safety_reporting_evaluations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.CaseId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.CaseId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.HasIndex(x => x.ReceiptDate);
        builder.Property(x => x.Causality).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Expectedness).HasMaxLength(50).IsRequired();
        builder.Property(x => x.EvaluationsJson).HasColumnType("jsonb");
        builder.Property(x => x.ApprovalStatus).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.ApprovalStatus);
        builder.Property(x => x.ApprovedByUserId).HasMaxLength(255);
        // Holds a whole signed GxPSigner manifest, which never fits varchar(255) (#5482, ADR-2519).
        builder.Property(x => x.EsignatureManifestId).HasColumnType("text");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
