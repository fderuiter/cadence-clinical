using Cadence.Apps.Ctms.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class DoaDelegationRecordConfiguration : IEntityTypeConfiguration<DoaDelegationRecord>
{
    public void Configure(EntityTypeBuilder<DoaDelegationRecord> builder)
    {
        builder.ToTable("doa_delegation_records");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SiteId).IsRequired();
        builder.Property(x => x.StaffUserId).IsRequired();
        builder.Property(x => x.TaskCode).IsRequired();
        builder.Property(x => x.StartDate).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().IsRequired();
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.IsDeleted).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).IsRequired();
        builder.Property(x => x.ReasonForChange).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasIndex(x => x.SiteId);
        builder.HasIndex(x => x.StaffUserId);
        builder.HasIndex(x => x.TaskCode);
    }
}
