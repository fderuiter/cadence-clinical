using Cadence.Apps.Execution.Domain.Cgt;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class CgtMilestoneEventConfiguration : IEntityTypeConfiguration<CgtMilestoneEvent>
{
    public void Configure(EntityTypeBuilder<CgtMilestoneEvent> builder)
    {
        builder.ToTable("cgt_milestone_events");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Stage).HasMaxLength(64).IsRequired();
        builder.Property(x => x.MilestoneType).HasMaxLength(128).IsRequired();
        builder.Property(x => x.LocationName).HasMaxLength(255);
        builder.Property(x => x.FacilityId).HasMaxLength(255);
        builder.Property(x => x.TemperatureStatus).HasMaxLength(64);
        builder.Property(x => x.CustodianId).HasMaxLength(255);
        builder.Property(x => x.CustodianName).HasMaxLength(255);
        builder.Property(x => x.CustodianRole).HasMaxLength(128);
        builder.Property(x => x.Carrier).HasMaxLength(255);
        builder.Property(x => x.TrackingNumber).HasMaxLength(255);
        builder.Property(x => x.SealId).HasMaxLength(255);
        builder.Property(x => x.DryShipperId).HasMaxLength(255);

        builder.HasIndex(x => x.ChainOfCustodyId);
        builder.HasIndex(x => x.StudyId);
    }
}
