using Cadence.Apps.Org.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Org.Infrastructure.Persistence.Configurations;

public class DelegationOfAuthorityConfiguration : IEntityTypeConfiguration<DelegationOfAuthority>
{
    public void Configure(EntityTypeBuilder<DelegationOfAuthority> builder)
    {
        builder.ToTable("delegations_of_authority");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DelegatorId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.DelegateeId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SiteId);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.DutiesJson).HasColumnType("jsonb");
        builder.Property(x => x.Signature).HasMaxLength(512);
        builder.Property(x => x.SignedPayloadJson).HasColumnType("jsonb");
        builder.Property(x => x.SignedBy).HasMaxLength(255);
        builder.Property(x => x.RevokedBy).HasMaxLength(255);
        builder.Property(x => x.RevocationReason).HasMaxLength(1000);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
