using Cadence.Apps.Knowledge.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Knowledge.Infrastructure.Persistence.Configurations;

public sealed class DelegationRecordPeriodConfiguration(DbContext dbContext) : IEntityTypeConfiguration<DelegationRecordPeriod>
{
    public void Configure(EntityTypeBuilder<DelegationRecordPeriod> builder)
    {
        builder.ToTable("delegation_record_periods");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DelegationRecordId).IsRequired();
        builder.Property(x => x.StudyCode).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteCode).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StaffUserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StaffName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Role).HasMaxLength(255).IsRequired();
        builder.Property(x => x.TaskCode).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Duties).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.PiSignatureHash).HasMaxLength(255);
        builder.Property(x => x.BatchTransactionId).HasMaxLength(100);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasOne<DelegationRecord>()
            .WithMany()
            .HasForeignKey(x => x.DelegationRecordId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.DelegationRecordId);
        builder.HasIndex(x => new { x.StudyCode, x.SiteCode });
        builder.ConfigureStandaloneBitemporal(dbContext);
    }
}
