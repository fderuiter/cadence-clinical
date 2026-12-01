using Cadence.Apps.Etmf.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Etmf.Infrastructure.Persistence.Configurations;

public sealed class TmfDocumentExpirationAlertStateConfiguration : IEntityTypeConfiguration<TmfDocumentExpirationAlertState>
{
    public void Configure(EntityTypeBuilder<TmfDocumentExpirationAlertState> builder)
    {
        builder.ToTable("tmf_document_expiration_alert_states");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.DocumentId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.WarningWindow).HasMaxLength(50).IsRequired();
        builder.Property(x => x.AlertedAt).IsRequired();
        builder.Property(x => x.Dispatched).IsRequired();
        builder.Property(x => x.NotificationId).HasMaxLength(255);
        builder.Property(x => x.Attempts).IsRequired();
        builder.Property(x => x.LastError).HasMaxLength(1000);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasOne<TmfDocument>()
            .WithMany()
            .HasForeignKey(x => x.DocumentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.DocumentId, x.WarningWindow }).IsUnique();
        builder.HasIndex(x => x.Dispatched);
        builder.HasIndex(x => x.DocumentId);
        builder.HasIndex(x => x.NotificationId);
        builder.HasIndex(x => x.WarningWindow);
    }
}
