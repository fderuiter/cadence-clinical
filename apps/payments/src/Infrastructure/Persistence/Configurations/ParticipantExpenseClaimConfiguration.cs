using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class ParticipantExpenseClaimConfiguration : IEntityTypeConfiguration<ParticipantExpenseClaim>
{
    public void Configure(EntityTypeBuilder<ParticipantExpenseClaim> builder)
    {
        builder.ToTable("payments_participant_expense_claims", t =>
        {
            t.HasCheckConstraint(
                "ck_payments_participant_expense_claims_status",
                "\"Status\" IN ('PENDING_REVIEW', 'APPROVED', 'REJECTED')");
        });
        builder.Ignore(x => x.IsWalletCredited);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.WalletId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.WalletId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.ExpenseDate).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Category).HasMaxLength(50).IsRequired();
        builder.Property(x => x.MerchantName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.GrossAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TaxDeduction).HasColumnType("numeric(18,4)");
        builder.Property(x => x.NetAmount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.ReceiptImageName).HasMaxLength(255);
        builder.Property(x => x.ReceiptOcrDataJson).HasColumnType("jsonb");
        builder.Property(x => x.IdempotencyKey).HasMaxLength(255);
        builder.HasIndex(x => new { x.WalletId, x.IdempotencyKey }).IsUnique();
        builder.Property(x => x.ReviewedBy).HasMaxLength(255);
        builder.Property(x => x.ReviewNotes).HasMaxLength(1000);
        builder.Property(x => x.DisbursementReference).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
    }
}
