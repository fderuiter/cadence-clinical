using Cadence.Apps.Knowledge.Domain;
using Cadence.Database.Temporal;
using Cadence.Kernel.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public sealed class ArchivedDutyEndorsementPeriodConfiguration(DbContext dbContext) : IEntityTypeConfiguration<ArchivedDutyEndorsementPeriod>
{
    public void Configure(EntityTypeBuilder<ArchivedDutyEndorsementPeriod> builder)
    {
        builder.ToTable("archived_duty_endorsement_periods");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(64);
        builder.Property(x => x.EndorsementId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StudyId)
            .HasConversion(v => v.Raw, raw => new KernelStudyCode(raw))
            .HasMaxLength(255)
            .IsRequired();
        builder.Property(x => x.SiteId)
            .HasConversion(v => v.Raw, raw => new KernelSiteCode(raw))
            .HasMaxLength(255)
            .IsRequired();
        builder.Property(x => x.StaffUserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StaffName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StaffRole).HasMaxLength(255).IsRequired();
        builder.Property(x => x.TaskCode).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Duties).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.SignedOff).IsRequired();
        builder.Property(x => x.PiSignatureHash).HasMaxLength(255);
        builder.Property(x => x.PiApprovedAt);
        builder.Property(x => x.BatchTransactionId).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasOne<ArchivedDutyEndorsement>()
            .WithMany()
            .HasForeignKey(x => x.EndorsementId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.EndorsementId);
        builder.HasIndex(x => new { x.StudyId, x.SiteId });
        builder.ConfigureStandaloneBitemporal(dbContext);
    }
}
