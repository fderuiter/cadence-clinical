using Cadence.Apps.Fileshare.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Fileshare.Infrastructure.Persistence.Configurations;

public sealed class FileAuditLogConfiguration : IEntityTypeConfiguration<FileAuditLog>
{
    public void Configure(EntityTypeBuilder<FileAuditLog> builder)
    {
        builder.ToTable("file_audit_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.FileRecordId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.Action).HasMaxLength(50).IsRequired();
        builder.Property(x => x.UserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Timestamp).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Detail).HasColumnType("jsonb");

        builder.HasOne<FileRecord>()
            .WithMany()
            .HasForeignKey(x => x.FileRecordId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.Action);
        builder.HasIndex(x => x.FileRecordId);
        builder.HasIndex(x => x.Timestamp);
        builder.HasIndex(x => x.UserId);
    }
}
