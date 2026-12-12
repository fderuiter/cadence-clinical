using Cadence.Apps.Ctms.Domain;
using Cadence.Kernel.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class CtmsDoaTaskEndorsementConfiguration : IEntityTypeConfiguration<CtmsDoaTaskEndorsement>
{
    public void Configure(EntityTypeBuilder<CtmsDoaTaskEndorsement> builder)
    {
        builder.ToTable("ctms_doa_task_endorsements");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(255);
        builder.Property(x => x.StudyId)
            .HasConversion(v => v.Raw, v => new KernelStudyCode(v))
            .HasMaxLength(255)
            .IsRequired();
        builder.Property(x => x.SiteId)
            .HasConversion(v => v.Raw, v => new KernelSiteCode(v))
            .HasMaxLength(255)
            .IsRequired();
        builder.Property(x => x.KernelGrantId);
        builder.Property(x => x.StaffUserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.TaskCodes).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.StartDate).HasMaxLength(50).IsRequired();
        builder.Property(x => x.EndDate).HasMaxLength(50);
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.IsDeleted).HasDefaultValue(false).IsRequired();
        builder.Property(x => x.SignedOff).IsRequired();
        builder.Property(x => x.SignOffAttempt).HasDefaultValue(0L).IsRequired();
        builder.Property(x => x.SignedOffAt);
        builder.Property(x => x.SignedOffBy).HasMaxLength(255);
        builder.Property(x => x.PiSignatureHash).HasMaxLength(255);
        builder.Property(x => x.RevokedAt);
        builder.Property(x => x.RevokedBy).HasMaxLength(255);
        builder.Property(x => x.LegacySourceTable).HasMaxLength(64);
        builder.Property(x => x.LegacySourceId).HasMaxLength(255);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasIndex(x => x.StudyId);
        builder.HasIndex(x => x.SiteId);
        builder.HasIndex(x => x.StaffUserId);
        builder.HasIndex(x => x.KernelGrantId);
    }
}
