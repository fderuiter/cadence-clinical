using Cadence.Apps.Fileshare.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Fileshare.Infrastructure.Persistence.Configurations;

public sealed class PlaybackAuditLogConfiguration : IEntityTypeConfiguration<PlaybackAuditLog>
{
    public void Configure(EntityTypeBuilder<PlaybackAuditLog> builder)
    {
        builder.ToTable("playback_audit_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.FileRecordId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.Event).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Source).HasMaxLength(50).IsRequired();
        builder.Property(x => x.SessionId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.UserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Timestamp).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();

        builder.HasOne<FileRecord>()
            .WithMany()
            .HasForeignKey(x => x.FileRecordId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.Event);
        builder.HasIndex(x => x.FileRecordId);
        builder.HasIndex(x => x.SessionId);
        builder.HasIndex(x => x.UserId);
    }
}
