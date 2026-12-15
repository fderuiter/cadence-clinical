using Cadence.Kernel.Domain.Entities;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Kernel.Persistence.Trust;

internal sealed class PrivilegedSessionActivityConfiguration : IEntityTypeConfiguration<PrivilegedSessionActivityRecord>
{
    public void Configure(EntityTypeBuilder<PrivilegedSessionActivityRecord> builder)
    {
        builder.ToTable("privileged_session_activities");
        builder.HasKey(x => new { x.TenantId, x.SessionKey });
        builder.Property(x => x.SessionKey).HasMaxLength(256).IsRequired();
        builder.Property(x => x.ActorId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.LastActivityAt).IsRequired();
        builder.Property(x => x.ClearedAt);
        builder.Property(x => x.UpdatedAt).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.ActorId });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AuthorityRevocationConfiguration : IEntityTypeConfiguration<AuthorityRevocationRecord>
{
    public void Configure(EntityTypeBuilder<AuthorityRevocationRecord> builder)
    {
        builder.ToTable("authority_revocations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ActorId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.SessionId).HasMaxLength(256);
        builder.Property(x => x.RevokedAt).IsRequired();
        builder.Property(x => x.Reason).HasMaxLength(512).IsRequired();
        builder.Property(x => x.RevokedBy).HasMaxLength(256).IsRequired();
        builder.Property(x => x.AuditEntryId).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.SessionId });
        builder.HasIndex(x => new { x.TenantId, x.ActorId, x.RevokedAt });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RefreshTokenFamilyConfiguration : IEntityTypeConfiguration<RefreshTokenFamilyRecord>
{
    public void Configure(EntityTypeBuilder<RefreshTokenFamilyRecord> builder)
    {
        builder.ToTable("refresh_token_families");
        builder.HasKey(x => x.FamilyId);
        builder.Property(x => x.FamilyId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.ActorId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.ClientId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.SessionId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.IsPrivileged).IsRequired();
        builder.Property(x => x.HasMfa).IsRequired();
        builder.Property(x => x.AuthenticatedAt).IsRequired();
        builder.Property(x => x.LastActivityAt).IsRequired();
        builder.Property(x => x.ExpiresAt).IsRequired();
        builder.Property(x => x.CurrentGeneration).IsRequired();
        builder.Property(x => x.IsRevoked).IsRequired();
        builder.Property(x => x.RevokedAt);
        builder.Property(x => x.RevocationReason).HasMaxLength(512);
        builder.HasIndex(x => new { x.TenantId, x.ActorId });
        builder.HasIndex(x => new { x.TenantId, x.SessionId });
        builder.HasAlternateKey(x => new { x.TenantId, x.FamilyId });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RefreshTokenGenerationConfiguration : IEntityTypeConfiguration<RefreshTokenGenerationRecord>
{
    public void Configure(EntityTypeBuilder<RefreshTokenGenerationRecord> builder)
    {
        builder.ToTable("refresh_token_generations");
        builder.HasKey(x => x.TokenHash);
        builder.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
        builder.Property(x => x.FamilyId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.Generation).IsRequired();
        builder.Property(x => x.ExpiresAt).IsRequired();
        builder.Property(x => x.IsConsumed).IsRequired();
        builder.Property(x => x.ConsumedAt);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.FamilyId, x.Generation });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RefreshTokenFamilyRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FamilyId })
            .HasPrincipalKey(x => new { x.TenantId, x.FamilyId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
