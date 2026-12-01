using Cadence.Apps.Econsent.Domain;
using Cadence.Security.FieldProtection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Econsent.Infrastructure.Persistence.Configurations;

public class EtmfArchivalDeliveryConfiguration : IEntityTypeConfiguration<EtmfArchivalDelivery>
{
    public void Configure(EntityTypeBuilder<EtmfArchivalDelivery> builder)
    {
        builder.ToTable("etmf_archival_deliveries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CorrelationId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.CorrelationId).IsUnique();
        builder.Property(x => x.TemplateId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.TemplateId);
        builder.Property(x => x.SubjectPseudonym).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SubjectPseudonym);
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SiteId).HasMaxLength(255);
        builder.Property(x => x.EtmfDocumentId).HasMaxLength(36);
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
