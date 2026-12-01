using Cadence.Apps.Knowledge.Domain;
using Cadence.Database.Temporal;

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
        ArchivedDutyEndorsementConfiguration.ConfigureSharedFields(builder);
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
