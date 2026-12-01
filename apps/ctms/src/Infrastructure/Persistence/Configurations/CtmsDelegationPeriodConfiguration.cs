using Cadence.Apps.Ctms.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class CtmsDelegationPeriodConfiguration(DbContext dbContext) : IEntityTypeConfiguration<CtmsDelegationPeriod>
{
    public void Configure(EntityTypeBuilder<CtmsDelegationPeriod> builder)
    {
        builder.ToTable("ctms_delegation_periods");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DelegationId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.StudyCode).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteCode).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StaffUserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.TaskCodes).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.StartDate).HasMaxLength(50).IsRequired();
        builder.Property(x => x.EndDate).HasMaxLength(50);
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.SignedOff).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasOne<CtmsDelegation>()
            .WithMany()
            .HasForeignKey(x => x.DelegationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.DelegationId);
        builder.HasIndex(x => new { x.SiteCode, x.StudyCode });
        builder.ConfigureStandaloneBitemporal(dbContext);
    }
}
