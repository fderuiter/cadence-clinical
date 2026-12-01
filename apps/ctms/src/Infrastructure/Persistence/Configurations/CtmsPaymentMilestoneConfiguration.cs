using Cadence.Apps.Ctms.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class CtmsPaymentMilestoneConfiguration : IEntityTypeConfiguration<CtmsPaymentMilestone>
{
    public void Configure(EntityTypeBuilder<CtmsPaymentMilestone> builder)
    {
        builder.ToTable("ctms_payment_milestones");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.GrantId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.MilestoneName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.TriggerCondition).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Amount).IsRequired();
        builder.Property(x => x.IsTriggered).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasOne<CtmsInvestigatorGrant>()
            .WithMany()
            .HasForeignKey(x => x.GrantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.GrantId);
    }
}
