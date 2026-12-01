using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

public class ParticipantTransactionConfiguration : IEntityTypeConfiguration<ParticipantTransaction>
{
    public void Configure(EntityTypeBuilder<ParticipantTransaction> builder)
    {
        builder.ToTable("payments_participant_transactions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.WalletId).HasMaxLength(36).IsRequired();
        builder.HasIndex(x => x.WalletId);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.TransactionType).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.TransactionType);
        builder.Property(x => x.Amount).HasColumnType("numeric(18,4)");
        builder.Property(x => x.BalanceAfter).HasColumnType("numeric(18,4)");
        builder.Property(x => x.ReferenceId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.ReferenceId);
        builder.Property(x => x.IdempotencyKey).HasMaxLength(255);
        builder.HasIndex(x => new { x.WalletId, x.TransactionType, x.ReferenceId }).IsUnique();
        builder.HasIndex(x => new { x.WalletId, x.IdempotencyKey }).IsUnique();
        builder.Property(x => x.Description).HasMaxLength(500).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.VersionIndex).IsConcurrencyToken();
    }
}
