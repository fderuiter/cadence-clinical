using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class ErpSyncLogConfiguration : IEntityTypeConfiguration<ErpSyncLog>
{
    public void Configure(EntityTypeBuilder<ErpSyncLog> builder)
    {
        builder.ToTable("payments_erp_sync_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.InvoiceId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.InvoiceId);
        builder.Property(x => x.ErpSystem).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.ErpSystem);
        builder.Property(x => x.SyncDirection).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.PayloadJson).HasColumnType("jsonb");
        builder.Property(x => x.ResponseDataJson).HasColumnType("jsonb");
        builder.Property(x => x.ExternalReference).HasMaxLength(100);
        builder.HasIndex(x => x.ExternalReference);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
