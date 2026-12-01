using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class SelfBillingInvoiceConfiguration : IEntityTypeConfiguration<SelfBillingInvoice>
{
    public void Configure(EntityTypeBuilder<SelfBillingInvoice> builder)
    {
        builder.ToTable("payments_self_billing_invoices", t =>
        {
            t.HasCheckConstraint(
                "ck_payments_self_billing_invoices_status",
                "\"Status\" IN ('DRAFT', 'APPROVED', 'RECONCILED', 'CANCELLED')");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.InvoiceNumber).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.InvoiceNumber).IsUnique();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.ContractId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.ContractId);
        builder.Property(x => x.BillingCycle).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.BillingCycle);
        builder.Property(x => x.PeriodStart).HasMaxLength(50).IsRequired();
        builder.Property(x => x.PeriodEnd).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.TotalBaseAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TotalOverheadAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TotalPatientStipend).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TotalTravelReimbursement).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TotalGrossAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TotalHoldbackAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TotalNetAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.ApprovedBy).HasMaxLength(255);
        builder.Property(x => x.ErpSystem).HasMaxLength(50);
        builder.Property(x => x.ErpReferenceId).HasMaxLength(100);
        builder.HasIndex(x => x.ErpReferenceId);
        builder.Property(x => x.ErpSyncStatus).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.ErpSyncStatus);
        builder.Property(x => x.ReconciledBy).HasMaxLength(255);
        builder.Property(x => x.ReconciliationReference).HasMaxLength(255);
        builder.Property(x => x.ReconciliationNotes).HasMaxLength(1000);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
