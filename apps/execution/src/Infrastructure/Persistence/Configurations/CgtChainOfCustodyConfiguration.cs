using Cadence.Apps.Execution.Domain.Cgt;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class CgtChainOfCustodyConfiguration : IEntityTypeConfiguration<CgtChainOfCustody>
{
    public void Configure(EntityTypeBuilder<CgtChainOfCustody> builder)
    {
        builder.ToTable("cgt_chains_of_custody");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Din).HasMaxLength(255).IsRequired();
        builder.Property(x => x.BatchId).HasMaxLength(255);
        builder.Property(x => x.CollectionSiteId).HasMaxLength(255);
        builder.Property(x => x.ManufacturingFacilityId).HasMaxLength(255);
        builder.Property(x => x.Status).HasMaxLength(64).IsRequired();
        builder.Property(x => x.CurrentStage).HasMaxLength(64).IsRequired();
        builder.Property(x => x.UnlockToken).HasMaxLength(512);

        builder.HasIndex(x => new { x.StudyId, x.SubjectId }).IsUnique();
        builder.HasIndex(x => x.Din);
    }
}
