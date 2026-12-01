using Cadence.Apps.Execution.Domain.Cgt;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class CgtVialReturnReconciliationConfiguration : IEntityTypeConfiguration<CgtVialReturnReconciliation>
{
    public void Configure(EntityTypeBuilder<CgtVialReturnReconciliation> builder)
    {
        builder.ToTable("cgt_vial_return_reconciliations");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SubjectId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.KitNumber).HasMaxLength(255).IsRequired();
        builder.Property(x => x.VialIdentifier).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Disposition).HasMaxLength(64).IsRequired();
        builder.Property(x => x.LoggedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.CertificateId).HasMaxLength(255);

        builder.HasIndex(x => x.StudyId);
        builder.HasIndex(x => x.VialIdentifier);
    }
}
