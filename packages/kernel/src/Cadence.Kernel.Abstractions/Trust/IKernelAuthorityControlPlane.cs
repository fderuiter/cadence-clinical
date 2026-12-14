using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Trust;

/// <summary>Result of checking durable actor-wide and session-scoped revocations in the Clinical Kernel.</summary>
public sealed record KernelRevocationCheckResult(
    [property: JsonPropertyName("is_revoked")] bool IsRevoked,
    [property: JsonPropertyName("revoked_at")] DateTimeOffset? RevokedAt,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("scope")] string? Scope);

/// <summary>Result of persisting a durable actor-wide or session-scoped revocation with a 21 CFR Part 11 audit entry.</summary>
public sealed record KernelRevocationRecordResult(
    [property: JsonPropertyName("revocation_id")] Guid RevocationId,
    [property: JsonPropertyName("audit_entry_id")] Guid AuditEntryId,
    [property: JsonPropertyName("audit_entry_hash")] string AuditEntryHash,
    [property: JsonPropertyName("revoked_at")] DateTimeOffset RevokedAt);

/// <summary>Request to issue a durable refresh-token family and initial hashed token generation in the Clinical Kernel.</summary>
public sealed record KernelIssueRefreshFamilyRequest(
    [property: JsonPropertyName("family_id")] string FamilyId,
    [property: JsonPropertyName("actor_id")] string ActorId,
    [property: JsonPropertyName("client_id")] string ClientId,
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("is_privileged")] bool IsPrivileged,
    [property: JsonPropertyName("has_mfa")] bool HasMfa,
    [property: JsonPropertyName("authenticated_at")] DateTimeOffset AuthenticatedAt,
    [property: JsonPropertyName("last_activity_at")] DateTimeOffset LastActivityAt,
    [property: JsonPropertyName("expires_at")] DateTimeOffset ExpiresAt,
    [property: JsonPropertyName("initial_token_hash")] string InitialTokenHash,
    [property: JsonPropertyName("access_token_expires_at")] DateTimeOffset AccessTokenExpiresAt);

/// <summary>Result of issuing a durable refresh-token family in the Clinical Kernel.</summary>
public sealed record KernelRefreshFamilyIssueResult(
    [property: JsonPropertyName("family_id")] string FamilyId,
    [property: JsonPropertyName("generation")] int Generation,
    [property: JsonPropertyName("access_token_expires_at")] DateTimeOffset AccessTokenExpiresAt,
    [property: JsonPropertyName("refresh_token_expires_at")] DateTimeOffset RefreshTokenExpiresAt);

/// <summary>Result of atomically validating and rotating a refresh token generation in the Clinical Kernel.</summary>
public sealed record KernelRefreshRotationResult(
    [property: JsonPropertyName("succeeded")] bool Succeeded,
    [property: JsonPropertyName("status_code")] int StatusCode,
    [property: JsonPropertyName("error_code")] string? ErrorCode = null,
    [property: JsonPropertyName("error_detail")] string? ErrorDetail = null,
    [property: JsonPropertyName("family_id")] string? FamilyId = null,
    [property: JsonPropertyName("actor_id")] string? ActorId = null,
    [property: JsonPropertyName("client_id")] string? ClientId = null,
    [property: JsonPropertyName("session_id")] string? SessionId = null,
    [property: JsonPropertyName("generation")] int Generation = 0,
    [property: JsonPropertyName("access_token_expires_at")] DateTimeOffset? AccessTokenExpiresAt = null,
    [property: JsonPropertyName("refresh_token_expires_at")] DateTimeOffset? RefreshTokenExpiresAt = null,
    [property: JsonPropertyName("audit_entry_id")] Guid? AuditEntryId = null);

/// <summary>Result of revoking a refresh family or all active families for an actor in the Clinical Kernel.</summary>
public sealed record KernelRefreshRevokeResult(
    [property: JsonPropertyName("revoked")] bool Found,
    [property: JsonPropertyName("revoked_family_count")] int RevokedFamilyCount,
    [property: JsonPropertyName("audit_entry_id")] Guid? AuditEntryId,
    [property: JsonPropertyName("revoked_at")] DateTimeOffset RevokedAt,
    [property: JsonPropertyName("actor_id")] string? ActorId = null,
    [property: JsonPropertyName("session_id")] string? SessionId = null);

/// <summary>
/// Kernel-owned durable authority, session-activity, refresh-family, and revocation control plane
/// (<c>kernel</c> schema, forced Tenant RLS, 21 CFR Part 11 Merkle-audited; CORE-NFR-703).
/// </summary>
public interface IKernelAuthorityControlPlane
{
    /// <summary>Returns the last recorded activity timestamp for a privileged session key, or <c>null</c> when absent or cleared.</summary>
    Task<DateTimeOffset?> GetSessionActivityAsync(
        TenantId tenantId,
        string sessionKey,
        CancellationToken cancellationToken = default);

    /// <summary>Records or advances the durable activity watermark for a privileged session.</summary>
    Task RecordSessionActivityAsync(
        TenantId tenantId,
        string sessionKey,
        string actorId,
        DateTimeOffset activityAt,
        CancellationToken cancellationToken = default);

    /// <summary>Marks a privileged session activity watermark cleared without deleting audited rows.</summary>
    Task ClearSessionActivityAsync(
        TenantId tenantId,
        string sessionKey,
        DateTimeOffset clearedAt,
        CancellationToken cancellationToken = default);

    /// <summary>Evaluates whether the actor or session is durably revoked at <paramref name="now"/>.</summary>
    Task<KernelRevocationCheckResult> CheckRevocationAsync(
        TenantId tenantId,
        string actorId,
        string? sessionId,
        DateTimeOffset now,
        DateTimeOffset? authenticatedAt = null,
        CancellationToken cancellationToken = default);

    /// <summary>Persists a durable session-scoped or actor-wide revocation with a 21 CFR Part 11 Merkle audit entry.</summary>
    Task<KernelRevocationRecordResult> RecordRevocationAsync(
        TenantId tenantId,
        string actorId,
        string? sessionId,
        DateTimeOffset revokedAt,
        string reason,
        string revokedBy,
        CancellationToken cancellationToken = default);

    /// <summary>Creates a durable refresh-token family and its generation-1 hashed token record.</summary>
    Task<KernelRefreshFamilyIssueResult> IssueRefreshFamilyAsync(
        TenantId tenantId,
        KernelIssueRefreshFamilyRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically validates policy ceilings, detects reuse (revoking the entire family and session with a
    /// 21 CFR Part 11 Merkle audit entry), confirms active Kernel authority, consumes the presented token hash,
    /// and inserts the rotated successor token hash.
    /// </summary>
    Task<KernelRefreshRotationResult> RotateRefreshTokenAsync(
        TenantId tenantId,
        string presentedTokenHash,
        string replacementTokenHash,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    /// <summary>Revokes a specific refresh family (optionally restricted to <paramref name="expectedActorId"/>) with a Merkle audit entry.</summary>
    Task<KernelRefreshRevokeResult> RevokeRefreshFamilyAsync(
        TenantId tenantId,
        string familyId,
        string? expectedActorId,
        DateTimeOffset revokedAt,
        string reason,
        string revokedBy,
        CancellationToken cancellationToken = default);

    /// <summary>Revokes all refresh families and active sessions (or a single session when <paramref name="sessionId"/> is supplied) for an actor with a Merkle audit entry.</summary>
    Task<KernelRefreshRevokeResult> RevokeActorAsync(
        TenantId tenantId,
        string actorId,
        string? sessionId,
        DateTimeOffset revokedAt,
        string reason,
        string revokedBy,
        CancellationToken cancellationToken = default);

    /// <summary>Returns true when <paramref name="familyId"/> exists in <paramref name="tenantId"/> and is revoked.</summary>
    Task<bool> IsRefreshFamilyRevokedAsync(
        TenantId tenantId,
        string familyId,
        CancellationToken cancellationToken = default);
}
