using Cadence.Apps.Ctms.Domain;
using Cadence.Database.Temporal;
using Cadence.Kernel.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class CtmsDoaTaskEndorsementPeriodConfiguration(DbContext dbContext) : IEntityTypeConfiguration<CtmsDoaTaskEndorsementPeriod>
{
    public void Configure(EntityTypeBuilder<CtmsDoaTaskEndorsementPeriod> builder)
    {
        builder.ToTable("ctms_doa_task_endorsement_periods");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(64);
        builder.Property(x => x.EndorsementId).HasMaxLength(255).IsRequired();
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
        builder.Property(x => x.SignedOff).IsRequired();
        builder.Property(x => x.SignedOffAt);
        builder.Property(x => x.SignedOffBy).HasMaxLength(255);
        builder.Property(x => x.PiSignatureHash).HasMaxLength(255);
        builder.Property(x => x.RevokedAt);
        builder.Property(x => x.RevokedBy).HasMaxLength(255);
        builder.Property(x => x.LegacySourceTable).HasMaxLength(64);
        builder.Property(x => x.LegacySourceId).HasMaxLength(255);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasOne<CtmsDoaTaskEndorsement>()
            .WithMany()
            .HasForeignKey(x => x.EndorsementId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.EndorsementId);
        builder.HasIndex(x => new { x.SiteId, x.StudyId });
        builder.ConfigureStandaloneBitemporal(dbContext);
    }
}
