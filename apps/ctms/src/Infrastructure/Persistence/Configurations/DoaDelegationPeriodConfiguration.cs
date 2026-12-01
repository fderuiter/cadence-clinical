using Cadence.Apps.Ctms.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class DoaDelegationPeriodConfiguration(DbContext dbContext) : IEntityTypeConfiguration<DoaDelegationPeriod>
{
    public void Configure(EntityTypeBuilder<DoaDelegationPeriod> builder)
    {
        builder.ToTable("doa_delegation_periods");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DelegationRecordId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteCode).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StaffUserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.TaskCode).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StartDate).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.PiSignatureHash).HasMaxLength(255);
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasOne<DoaDelegationRecord>()
            .WithMany()
            .HasForeignKey(x => x.DelegationRecordId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.DelegationRecordId);
        builder.HasIndex(x => x.SiteCode);
        builder.ConfigureStandaloneBitemporal(dbContext);
    }
}
