using Cadence.Apps.Quality.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Quality.Infrastructure.Persistence.Configurations;

public sealed class QualityAuditLogConfiguration : IEntityTypeConfiguration<QualityAuditLog>
{
    public void Configure(EntityTypeBuilder<QualityAuditLog> builder)
    {
        builder.ToTable("quality_audit_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.Timestamp).IsRequired();
        builder.Property(x => x.UserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.UserRole).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Action).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Details).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.RecordId).HasMaxLength(255);
        builder.Property(x => x.ChangeReason).HasMaxLength(1000);

        builder.HasIndex(x => x.Timestamp);
        builder.HasIndex(x => x.UserId);
    }
}
