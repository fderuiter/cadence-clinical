using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class ParticipantDisbursementConfiguration : IEntityTypeConfiguration<ParticipantDisbursement>
{
    public void Configure(EntityTypeBuilder<ParticipantDisbursement> builder)
    {
        builder.ToTable("payments_participant_disbursements", t =>
        {
            t.HasCheckConstraint(
                "ck_payments_participant_disbursements_status",
                "\"Status\" IN ('DISPATCHED', 'SETTLED', 'FAILED', 'CANCELLED')");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.WalletId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.WalletId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.Amount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.DisbursementType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ReferenceNumber).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.ReferenceNumber).IsUnique();
        builder.Property(x => x.IdempotencyKey).HasMaxLength(255);
        builder.HasIndex(x => new { x.WalletId, x.IdempotencyKey }).IsUnique();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
    }
}
