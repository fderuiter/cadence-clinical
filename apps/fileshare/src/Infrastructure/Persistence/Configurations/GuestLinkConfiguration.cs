using Cadence.Apps.Fileshare.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Fileshare.Infrastructure.Persistence.Configurations;

public sealed class GuestLinkConfiguration : IEntityTypeConfiguration<GuestLink>
{
    public void Configure(EntityTypeBuilder<GuestLink> builder)
    {
        builder.ToTable("guest_links");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.FileRecordId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.TokenHmac).HasMaxLength(128).IsRequired();
        builder.Property(x => x.ExpiresAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.AccessCount).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasOne<FileRecord>()
            .WithMany()
            .HasForeignKey(x => x.FileRecordId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.FileRecordId);
        builder.HasIndex(x => x.TokenHmac).IsUnique();
    }
}
