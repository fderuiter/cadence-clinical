using System;

using Cadence.Kernel.Domain.Entities;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Kernel.Persistence.Trust;

/// <summary>
/// Persistent entity record for <c>kernel.account_security_records</c> storing delegated account role stewardship
/// and deterministic timed lockout state under forced PostgreSQL Tenant RLS (<c>WORK-FEAT-768</c>–<c>771</c>).
/// </summary>
internal sealed class AccountSecurityEntityRecord
{
    public Guid AccountId { get; set; }

    public TenantId TenantId { get; set; }

    public string StoredRole { get; set; } = string.Empty;

    public RoleId? RoleId { get; set; }

    public string? Username { get; set; }

    public string? Email { get; set; }

    public bool IsLocked { get; set; }

    public int FailedAttemptCount { get; set; }

    public DateTimeOffset? LockedUntilUtc { get; set; }

    public int LockoutWindowSeconds { get; set; } = 900;

    public long SecurityRevision { get; set; } = 1;

    public string SecurityCounterValue { get; set; } = "0";

    public DateTimeOffset CreatedAtUtc { get; set; }

    public string CreatedBy { get; set; } = string.Empty;

    public DateTimeOffset? LastUnlockedAt { get; set; }

    public string? LastUnlockedBy { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }
}

internal sealed class AccountSecurityEntityConfiguration : IEntityTypeConfiguration<AccountSecurityEntityRecord>
{
    public void Configure(EntityTypeBuilder<AccountSecurityEntityRecord> builder)
    {
        builder.ToTable("account_security_records");
        builder.HasKey(x => x.AccountId);
        builder.Property(x => x.AccountId).ValueGeneratedNever();
        builder.Property(x => x.StoredRole).HasMaxLength(128).IsRequired();
        builder.Property(x => x.Username).HasMaxLength(256);
        builder.Property(x => x.Email).HasMaxLength(320);
        builder.Property(x => x.IsLocked).IsRequired();
        builder.Property(x => x.FailedAttemptCount).IsRequired();
        builder.Property(x => x.LockedUntilUtc);
        builder.Property(x => x.LockoutWindowSeconds).IsRequired();
        builder.Property(x => x.SecurityRevision).IsRequired().IsConcurrencyToken();
        builder.Property(x => x.SecurityCounterValue).HasMaxLength(128).IsRequired();
        builder.Property(x => x.CreatedAtUtc).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(256).IsRequired();
        builder.Property(x => x.LastUnlockedAt);
        builder.Property(x => x.LastUnlockedBy).HasMaxLength(256);
        builder.Property(x => x.UpdatedAtUtc).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.AccountId }).IsUnique();
        builder.HasIndex(x => new { x.TenantId, x.StoredRole });
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
