using System;

namespace Cadence.Kernel.Persistence.Trust;

/// <summary>Durable privileged session activity watermark stored in <c>kernel.privileged_session_activities</c>.</summary>
internal sealed class PrivilegedSessionActivityRecord
{
    public TenantId TenantId { get; set; }

    public string SessionKey { get; set; } = string.Empty;

    public string ActorId { get; set; } = string.Empty;

    public DateTimeOffset LastActivityAt { get; set; }

    public DateTimeOffset? ClearedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Durable actor-wide or session-scoped revocation record stored in <c>kernel.authority_revocations</c>.</summary>
internal sealed class AuthorityRevocationRecord
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public string ActorId { get; set; } = string.Empty;

    public string? SessionId { get; set; }

    public DateTimeOffset RevokedAt { get; set; }

    public string Reason { get; set; } = string.Empty;

    public string RevokedBy { get; set; } = string.Empty;

    public Guid AuditEntryId { get; set; }
}

/// <summary>Durable refresh-token family stored in <c>kernel.refresh_token_families</c>.</summary>
internal sealed class RefreshTokenFamilyRecord
{
    public string FamilyId { get; set; } = string.Empty;

    public TenantId TenantId { get; set; }

    public string ActorId { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    public string SessionId { get; set; } = string.Empty;

    public bool IsPrivileged { get; set; }

    public bool HasMfa { get; set; }

    public DateTimeOffset AuthenticatedAt { get; set; }

    public DateTimeOffset LastActivityAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public int CurrentGeneration { get; set; }

    public bool IsRevoked { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? RevocationReason { get; set; }
}

/// <summary>Durable hashed refresh-token generation stored in <c>kernel.refresh_token_generations</c>.</summary>
internal sealed class RefreshTokenGenerationRecord
{
    public string TokenHash { get; set; } = string.Empty;

    public TenantId TenantId { get; set; }

    public string FamilyId { get; set; } = string.Empty;

    public int Generation { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public bool IsConsumed { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
