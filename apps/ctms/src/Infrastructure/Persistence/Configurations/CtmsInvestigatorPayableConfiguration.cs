using Cadence.Apps.Ctms.Domain;
using Cadence.Database.Temporal;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Ctms.Infrastructure.Persistence.Configurations;

public sealed class CtmsInvestigatorPayableConfiguration : IEntityTypeConfiguration<CtmsInvestigatorPayable>
{
    public void Configure(EntityTypeBuilder<CtmsInvestigatorPayable> builder)
    {
        builder.ToTable("ctms_investigator_payables");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.GrantId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.MilestoneId).HasMaxLength(36);
        builder.Property(x => x.Amount).IsRequired();
        builder.Property(x => x.PaymentStatus).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasOne<CtmsInvestigatorGrant>()
            .WithMany()
            .HasForeignKey(x => x.GrantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CtmsPaymentMilestone>()
            .WithMany()
            .HasForeignKey(x => x.MilestoneId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => x.GrantId);
        builder.HasIndex(x => x.MilestoneId);
    }
}
