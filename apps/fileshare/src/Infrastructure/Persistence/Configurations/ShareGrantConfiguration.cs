using Cadence.Apps.Fileshare.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Fileshare.Infrastructure.Persistence.Configurations;

public sealed class ShareGrantConfiguration : IEntityTypeConfiguration<ShareGrant>
{
    public void Configure(EntityTypeBuilder<ShareGrant> builder)
    {
        builder.ToTable("share_grants");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.FileRecordId).HasMaxLength(36).IsRequired();
        builder.Property(x => x.GrantedToUserId).HasMaxLength(255);
        builder.Property(x => x.GrantedByUserId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Scope).HasMaxLength(50).IsRequired();
        builder.Property(x => x.PermissionLevel).HasMaxLength(50).IsRequired();
        builder.Property(x => x.IsDeleted).IsRequired();
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.VersionIndex).IsRequired();

        builder.HasOne<FileRecord>()
            .WithMany()
            .HasForeignKey(x => x.FileRecordId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.FileRecordId);
        builder.HasIndex(x => x.GrantedToUserId);
    }
}
