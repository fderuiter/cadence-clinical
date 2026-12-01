using System;

using Cadence.Apps.Payments.Domain;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Payments.Infrastructure.Persistence.Configurations;

/// <summary>
/// Participant wallet mapping. Processor references are encrypted at rest; bank routing and account numbers are
/// never stored, only their masks (#4770).
/// </summary>
public class ParticipantWalletConfiguration(IFieldEncryptor fieldEncryptor) : IEntityTypeConfiguration<ParticipantWallet>
{
    /// <summary>Encryption purpose (associated data) for <see cref="ParticipantWallet.VirtualCardProcessorReference"/>.</summary>
    public const string VirtualCardProcessorReferencePurpose = "payments.participant_wallets.virtual_card_processor_reference";

    /// <summary>Encryption purpose (associated data) for <see cref="ParticipantWallet.AchProcessorReference"/>.</summary>
    public const string AchProcessorReferencePurpose = "payments.participant_wallets.ach_processor_reference";

    /// <summary>Longest processor reference accepted, in characters.</summary>
    public const int MaxProcessorReferenceLength = 255;

    public void Configure(EntityTypeBuilder<ParticipantWallet> builder)
    {
        builder.ToTable("payments_participant_wallets");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.CurrentBalance).HasColumnType("numeric(18,4)");
        builder.Property(x => x.LifetimeStipends).HasColumnType("numeric(18,4)");
        builder.Property(x => x.LifetimeReimbursements).HasColumnType("numeric(18,4)");
        builder.Property(x => x.LifetimeDisbursements).HasColumnType("numeric(18,4)");
        builder.Property(x => x.TaxableYtd).HasColumnType("numeric(18,4)");
        builder.Property(x => x.AntiCoercionCap).HasColumnType("numeric(18,4)");
        builder.Property(x => x.AutoDisbursementThreshold).HasColumnType("numeric(18,4)");
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Status);
        builder.Property(x => x.W9Status).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.W9Status);
        builder.Property(x => x.TaxIdLastFour).HasMaxLength(4);
        builder.Property(x => x.CardType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CardStatus).HasMaxLength(50).IsRequired();
        builder.Property(x => x.VirtualCardProcessorReference)
            .IsEncrypted(fieldEncryptor, VirtualCardProcessorReferencePurpose, MaxProcessorReferenceLength);
        builder.Property(x => x.VirtualCardMask).HasMaxLength(50);
        builder.Property(x => x.VirtualCardExpiry).HasMaxLength(20);
        builder.Property(x => x.AchProcessorReference)
            .IsEncrypted(fieldEncryptor, AchProcessorReferencePurpose, MaxProcessorReferenceLength);
        builder.Property(x => x.AchRoutingMask).HasMaxLength(20);
        builder.Property(x => x.AchAccountMask).HasMaxLength(50);
        builder.Property(x => x.AchAccountHolder).HasMaxLength(255);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000);
        builder.Property<Guid>(StandaloneTenantModelExtensions.TenantPropertyName)
            .HasColumnName(StandaloneTenantModelExtensions.TenantPropertyName)
            .IsRequired();
        builder.HasIndex(
            StandaloneTenantModelExtensions.TenantPropertyName,
            nameof(ParticipantWallet.SubjectId),
            nameof(ParticipantWallet.StudyId))
            .IsUnique();
    }
}
