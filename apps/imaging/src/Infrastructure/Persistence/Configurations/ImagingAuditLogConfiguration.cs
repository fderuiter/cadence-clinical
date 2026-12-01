using Cadence.Apps.Imaging.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Imaging.Infrastructure.Persistence.Configurations;

public class ImagingAuditLogConfiguration : IEntityTypeConfiguration<ImagingAuditLog>
{
    public void Configure(EntityTypeBuilder<ImagingAuditLog> builder)
    {
        builder.ToTable("imaging_audit_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.StudyEnvelopeId).HasMaxLength(36);
        builder.HasIndex(x => x.StudyEnvelopeId);
        builder.Property(x => x.Action).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.Action);
        builder.Property(x => x.ActorId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.ActorId);
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.DetailsJson).HasColumnType("jsonb");
    }
}
