using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class InvoiceLineItemConfiguration : IEntityTypeConfiguration<InvoiceLineItem>
{
    public void Configure(EntityTypeBuilder<InvoiceLineItem> builder)
    {
        builder.ToTable("payments_invoice_line_items");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.InvoiceId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.InvoiceId);
        builder.Property(x => x.PayableId).HasMaxLength(36);
        builder.HasIndex(x => x.PayableId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.VisitCode).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.VisitCode);
        builder.Property(x => x.ProcedureCode).HasMaxLength(100);
        builder.Property(x => x.ProcedureName).HasMaxLength(255);
        builder.Property(x => x.BaseAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.OverheadAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.PatientStipend).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TravelReimbursement).HasColumnType("numeric(18,4)");
        builder.Property(x => x.GrossAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.WithholdingRate).HasColumnType("numeric(18,4)");
        builder.Property(x => x.WithholdingAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.NetAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
