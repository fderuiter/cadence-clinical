using Cadence.Apps.Interop.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class EhrReconciliationCandidateRecordConfiguration : IEntityTypeConfiguration<EhrReconciliationCandidateRecord>
{
    public void Configure(EntityTypeBuilder<EhrReconciliationCandidateRecord> builder)
    {
        builder.ToTable("ehr_reconciliation_candidates");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.SubjectPseudonym).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectPseudonym);
        builder.Property(x => x.EhrSystemId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.EhrSystemId);
        builder.Property(x => x.FhirResourceType).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.FhirResourceType);
        builder.Property(x => x.FhirResourceId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.FhirResourceId);
        builder.HasIndex(x => x.SourceTimestamp);
        builder.Property(x => x.SourceTimestampRaw).HasMaxLength(64);
        builder.Property(x => x.SourceTimestampPrecision).HasMaxLength(16);
        builder.Property(x => x.SourceOffsetMinutes);
        builder.Property(x => x.SourceTimeZone).HasMaxLength(64);
        builder.Property(x => x.TargetDomain).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.TargetDomain);
        builder.Property(x => x.TargetVariable).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TargetVariable);
        builder.Property(x => x.CdashTestcd).HasMaxLength(100);
        builder.Property(x => x.CdashTest).HasMaxLength(255);
        builder.Property(x => x.CandidateValueJson).HasColumnType("jsonb");
        builder.Property(x => x.CandidateUnit).HasMaxLength(50);
        builder.Property(x => x.CurrentEcrfValueJson).HasColumnType("jsonb");
        builder.Property(x => x.DiscrepancyType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.MappingProvenance).HasMaxLength(500).IsRequired();
        builder.Property(x => x.RawFhirResourceJson).HasColumnType("jsonb");
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.ResolutionAction).HasMaxLength(50);
        builder.Property(x => x.ResolutionReason).HasMaxLength(1000);
        builder.Property(x => x.ResolvedBy).HasMaxLength(255);
        builder.Property(x => x.ElectronicSignatureJson).HasColumnType("jsonb");
        builder.Property(x => x.ClinicalQueryId).HasMaxLength(36);
        builder.HasIndex(x => x.ClinicalQueryId);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
