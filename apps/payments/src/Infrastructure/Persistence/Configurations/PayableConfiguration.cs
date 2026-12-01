using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class PayableConfiguration : IEntityTypeConfiguration<Payable>
{
    public void Configure(EntityTypeBuilder<Payable> builder)
    {
        builder.ToTable("payments_payables", t =>
        {
            t.HasCheckConstraint(
                "ck_payments_payables_status",
                "\"Status\" IN ('TRIGGERED', 'VERIFIED', 'INVOICED', 'CANCELLED')");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.ContractId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.ContractId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.VisitCode).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.VisitCode);
        builder.Property(x => x.FormId).HasMaxLength(100);
        builder.HasIndex(x => x.FormId);
        builder.Property(x => x.ProcedureCode).HasMaxLength(100);
        builder.Property(x => x.ProcedureName).HasMaxLength(255);
        builder.Property(x => x.TriggerType).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.TriggerType);
        builder.Property(x => x.TriggerEventId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TriggerEventId).IsUnique();
        builder.Property(x => x.TriggerSource).HasMaxLength(100).IsRequired();
        builder.Property(x => x.BaseAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.OverheadAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.PatientStipendAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TravelReimbursementAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.GrossAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.WithholdingRate).HasColumnType("numeric(18,4)");
        builder.Property(x => x.WithholdingAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.NetAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => x.IsSdvGated);
        builder.Property(x => x.SdvVerifiedBy).HasMaxLength(255);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
