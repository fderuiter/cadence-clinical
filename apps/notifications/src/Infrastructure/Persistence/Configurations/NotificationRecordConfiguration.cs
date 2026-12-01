using Cadence.Apps.Notifications.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Notifications.Infrastructure.Persistence.Configurations;

public class NotificationRecordConfiguration : IEntityTypeConfiguration<NotificationRecord>
{
    public void Configure(EntityTypeBuilder<NotificationRecord> builder)
    {
        builder.ToTable("notification_records");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.RecipientUserId).HasMaxLength(255);
        builder.HasIndex(x => x.RecipientUserId);
        builder.Property(x => x.RecipientRoleId).HasMaxLength(255);
        builder.HasIndex(x => x.RecipientRoleId);
        builder.Property(x => x.Category).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Priority).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Channels).HasMaxLength(255).IsRequired();
        builder.Property(x => x.RelatedEntityId).HasMaxLength(255);
        builder.Property(x => x.RelatedEntityType).HasMaxLength(255);
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.DeliveryState).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
