using System;

using Cadence.Apps.Knowledge.Domain;
using Cadence.Kernel.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public sealed class ArchivedDutyEndorsementConfiguration : IEntityTypeConfiguration<ArchivedDutyEndorsement>
{
    public void Configure(EntityTypeBuilder<ArchivedDutyEndorsement> builder)
    {
        builder.ToTable("archived_duty_endorsements");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(255);
        ConfigureSharedFields(builder);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.ArchivedAt).IsRequired();

        builder.HasIndex(x => new { x.StudyId, x.SiteId });
        builder.HasIndex(x => x.StaffUserId);
    }

    internal static void ConfigureSharedFields<TEntity>(EntityTypeBuilder<TEntity> builder)
        where TEntity : class
    {
        builder.Property<KernelStudyCode>(nameof(ArchivedDutyEndorsement.StudyId))
            .HasConversion(v => v.Raw, raw => new KernelStudyCode(raw))
            .HasMaxLength(255)
            .IsRequired();
        builder.Property<KernelSiteCode>(nameof(ArchivedDutyEndorsement.SiteId))
            .HasConversion(v => v.Raw, raw => new KernelSiteCode(raw))
            .HasMaxLength(255)
            .IsRequired();
        builder.Property<string>(nameof(ArchivedDutyEndorsement.StaffUserId)).HasMaxLength(255).IsRequired();
        builder.Property<string>(nameof(ArchivedDutyEndorsement.StaffName)).HasMaxLength(255).IsRequired();
        builder.Property<string>(nameof(ArchivedDutyEndorsement.StaffRole)).HasMaxLength(255).IsRequired();
        builder.Property<string>(nameof(ArchivedDutyEndorsement.TaskCode)).HasMaxLength(100).IsRequired();
        builder.Property<string>(nameof(ArchivedDutyEndorsement.Duties)).IsRequired();
        builder.Property<string>(nameof(ArchivedDutyEndorsement.Status)).HasMaxLength(50).IsRequired();
        builder.Property<bool>(nameof(ArchivedDutyEndorsement.SignedOff)).IsRequired();
        builder.Property<string?>(nameof(ArchivedDutyEndorsement.PiSignatureHash)).HasMaxLength(255);
        builder.Property<DateTimeOffset?>(nameof(ArchivedDutyEndorsement.PiApprovedAt));
        builder.Property<string?>(nameof(ArchivedDutyEndorsement.BatchTransactionId)).HasMaxLength(100);
        builder.Property<string>(nameof(ArchivedDutyEndorsement.CreatedBy)).HasMaxLength(255).IsRequired();
    }
}
