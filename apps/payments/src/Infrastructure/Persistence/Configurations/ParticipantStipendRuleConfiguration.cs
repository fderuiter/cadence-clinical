using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class ParticipantStipendRuleConfiguration : IEntityTypeConfiguration<ParticipantStipendRule>
{
    public void Configure(EntityTypeBuilder<ParticipantStipendRule> builder)
    {
        builder.ToTable("payments_participant_stipend_rules");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.VisitCode).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.VisitCode);
        builder.Property(x => x.VisitName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ProcedureCode).HasMaxLength(100);
        builder.Property(x => x.Amount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.AntiCoercionCap).HasColumnType("numeric(18,4)");
        builder.Property(x => x.AutoDisbursementThreshold).HasColumnType("numeric(18,4)");
        builder.Property(x => x.MilestoneCode).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
