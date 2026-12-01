using Cadence.Apps.Eisf.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Eisf.Infrastructure.Persistence.Configurations;

public class IsfAuditLogConfiguration : IEntityTypeConfiguration<IsfAuditLog>
{
    public void Configure(EntityTypeBuilder<IsfAuditLog> builder)
    {
        builder.ToTable("isf_audit_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.HasIndex(x => x.Timestamp);
        builder.Property(x => x.ActorId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.ActorId);
        builder.Property(x => x.ActorRole).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Action).HasMaxLength(50).IsRequired();
        builder.Property(x => x.DocumentId).HasMaxLength(36);
        builder.HasIndex(x => x.DocumentId);
        builder.Property(x => x.Details).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.TenantId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.PreviousDigest).HasMaxLength(64);
        builder.Property(x => x.Sha256Digest).HasMaxLength(64);
    }
}
