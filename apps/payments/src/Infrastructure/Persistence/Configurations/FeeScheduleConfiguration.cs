using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class FeeScheduleConfiguration : IEntityTypeConfiguration<FeeSchedule>
{
    public void Configure(EntityTypeBuilder<FeeSchedule> builder)
    {
        builder.ToTable("payments_fee_schedules");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.ContractId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.ContractId);
        builder.Property(x => x.VisitCode).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.VisitCode);
        builder.Property(x => x.ActivityId).HasMaxLength(100);
        builder.Property(x => x.FormId).HasMaxLength(100);
        builder.HasIndex(x => x.FormId);
        builder.Property(x => x.ProcedureCode).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ProcedureName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.BaseAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.OverheadPercentage).HasColumnType("numeric(18,4)");
        builder.Property(x => x.WithholdingPercentage).HasColumnType("numeric(18,4)");
        builder.Property(x => x.PatientStipend).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TravelReimbursement).HasColumnType("numeric(18,4)");
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
