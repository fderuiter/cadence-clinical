using Cadence.Apps.Execution.Domain.Supply;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Execution.Infrastructure.Persistence.Configurations;

public sealed class IpKitReconciliationCertificateConfiguration : IEntityTypeConfiguration<IpKitReconciliationCertificate>
{
    public void Configure(EntityTypeBuilder<IpKitReconciliationCertificate> builder)
    {
        builder.ToTable("ip_kit_reconciliation_certificates");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.CertificateId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.BatchNumber).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.IssuedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.KitNumbersJson).IsRequired();
        builder.Property(x => x.SummaryJson).IsRequired();
        builder.Property(x => x.DigitalSignature).HasMaxLength(500).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasIndex(x => x.CertificateId).IsUnique();
    }
}
