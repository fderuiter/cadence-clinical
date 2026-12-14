using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cadence.Apps.Gateway;

/// <summary>Registration payload for creating a refresh-token family bound to an authenticated session.</summary>
public sealed record RefreshTokenFamilyIssueRequest(
    string ActorId,
    string TenantCode,
    string ClientId,
    string SessionId,
    bool IsPrivileged,
    bool HasMfa,
    DateTimeOffset AuthenticatedAt,
    string? SmartPatient = null,
    IReadOnlyList<string>? SmartScopes = null);

/// <summary>Issued or rotated refresh/access credential pair metadata.</summary>
public sealed record RefreshTokenPair(
    string RefreshToken,
    string FamilyId,
    int Generation,
    DateTimeOffset AccessTokenExpiresAt,
    DateTimeOffset RefreshTokenExpiresAt);

/// <summary>Outcome of attempting to rotate a refresh credential.</summary>
public sealed record RefreshTokenRotationResult(
    bool Succeeded,
    int StatusCode,
    string? ErrorCode = null,
    string? ErrorDetail = null,
    RefreshTokenPair? Pair = null);

/// <summary>
/// Manages refresh-token rotation with reuse-triggered refresh-family revocation, 24-hour refresh ceilings,
/// privileged session ceilings (8h absolute, 15m inactivity, MFA), and 1-second Kernel authority freshness checks
/// via <see cref="IClock"/> (PLAT-FEAT-701, CORE-FEAT-731).
/// </summary>
public interface IRefreshTokenFamilyService
{
    RefreshTokenPair IssueFamily(RefreshTokenFamilyIssueRequest request);

    ValueTask<RefreshTokenPair> IssueFamilyAsync(RefreshTokenFamilyIssueRequest request, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(IssueFamily(request));

    ValueTask<RefreshTokenRotationResult> RotateAsync(string refreshToken, CancellationToken cancellationToken = default);

    bool RevokeFamily(string familyId, string reason);

    ValueTask<bool> RevokeFamilyAsync(string familyId, string reason, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(RevokeFamily(familyId, reason));

    /// <summary>Revokes <paramref name="familyId"/> only if it belongs to <paramref name="tenantId"/> and <paramref name="actorId"/>.</summary>
    bool RevokeFamilyForCaller(string familyId, string tenantId, string actorId, string reason);

    ValueTask<bool> RevokeFamilyForCallerAsync(string familyId, string tenantId, string actorId, string reason, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(RevokeFamilyForCaller(familyId, tenantId, actorId, reason));

    int RevokeActor(string tenantId, string actorId, string reason);

    ValueTask<int> RevokeActorAsync(string tenantId, string actorId, string reason, string? sessionId = null, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(RevokeActor(tenantId, actorId, reason));

    bool IsFamilyRevoked(string familyId);

    ValueTask<bool> IsFamilyRevokedAsync(string familyId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(IsFamilyRevoked(familyId));
}

public sealed class RefreshTokenFamilyService(
    IAuthorityFreshnessService authorityFreshness,
    ISessionActivityTracker activityTracker,
    IClock clock,
    ILogger<RefreshTokenFamilyService>? logger = null) : IRefreshTokenFamilyService
{
    /// <summary>Maximum lifetime of a refresh token family (24 hours per PLAT-FEAT-701).</summary>
    public static readonly TimeSpan MaxRefreshTokenLifetime = TimeSpan.FromHours(24);

    private readonly ILogger<RefreshTokenFamilyService> _logger = logger ?? NullLogger<RefreshTokenFamilyService>.Instance;
    private readonly ConcurrentDictionary<string, RefreshFamilyState> _families = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RefreshTokenRecord> _tokensByHash = new(StringComparer.Ordinal);

    public RefreshTokenPair IssueFamily(RefreshTokenFamilyIssueRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ActorId) || string.IsNullOrWhiteSpace(request.TenantCode))
        {
            throw new ArgumentException("ActorId and TenantCode are required to issue a refresh family.");
        }

        var now = clock.UtcNow;
        string familyId = $"rfam-{Guid.NewGuid():N}";
        DateTimeOffset refreshExpiresAt = now.Add(MaxRefreshTokenLifetime);
        if (request.IsPrivileged)
        {
            var privilegedCeiling = request.AuthenticatedAt.ToUniversalTime().Add(GatewaySessionPolicyMiddleware.MaxPrivilegedSessionDuration);
            if (privilegedCeiling < refreshExpiresAt)
            {
                refreshExpiresAt = privilegedCeiling;
            }
        }

        var family = new RefreshFamilyState(
            familyId,
            request.ActorId.Trim(),
            request.TenantCode.Trim(),
            request.ClientId?.Trim() ?? string.Empty,
            request.SessionId?.Trim() ?? familyId,
            request.IsPrivileged,
            request.HasMfa,
            request.AuthenticatedAt.ToUniversalTime(),
            now,
            refreshExpiresAt);

        _families[familyId] = family;

        string sessionKey = GatewaySessionPolicyMiddleware.BuildSessionKey(family.TenantCode, family.ActorId, family.SessionId);
        activityTracker.RecordActivity(sessionKey, now);

        return MintTokenForFamily(family, now);
    }

    public async ValueTask<RefreshTokenRotationResult> RotateAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return Denied(StatusCodes.Status401Unauthorized, "INVALID_REFRESH_TOKEN", "Refresh token is required.");
        }

        string tokenHash = HmacSigner.ComputeSha256Hash(refreshToken.Trim());
        if (!_tokensByHash.TryGetValue(tokenHash, out var tokenRecord)
            || !_families.TryGetValue(tokenRecord.FamilyId, out var family))
        {
            return Denied(StatusCodes.Status401Unauthorized, "INVALID_REFRESH_TOKEN", "Refresh token is unknown or invalid.");
        }

        var now = clock.UtcNow;

        // First validate state and reuse under the family's lock before calling out to Kernel.
        lock (family.SyncRoot)
        {
            // Reuse of a consumed (already rotated) or revoked token revokes the entire refresh family immediately.
            if (tokenRecord.IsConsumed || family.IsRevoked)
            {
                RevokeFamilyLocked(family, now, "REFRESH_TOKEN_REUSE_DETECTED");
                return Denied(
                    StatusCodes.Status401Unauthorized,
                    "REFRESH_FAMILY_REVOKED",
                    "Refresh credential reuse detected; the refresh family has been revoked and no replacement credential was issued.");
            }

            if (now >= family.ExpiresAt || now >= tokenRecord.ExpiresAt)
            {
                return Denied(StatusCodes.Status401Unauthorized, "REFRESH_TOKEN_EXPIRED", "Refresh credential has expired.");
            }

            if (family.IsPrivileged)
            {
                if (!family.HasMfa)
                {
                    return Denied(StatusCodes.Status403Forbidden, "PRIVILEGED_MFA_REQUIRED", "Privileged refresh requires verified MFA.");
                }

                if ((now - family.AuthenticatedAt) >= GatewaySessionPolicyMiddleware.MaxPrivilegedSessionDuration)
                {
                    return Denied(
                        StatusCodes.Status401Unauthorized,
                        "SESSION_ABSOLUTE_CEILING_EXCEEDED",
                        "Refresh cannot extend a privileged session past 8 hours from authentication.");
                }

                DateTimeOffset effectiveLastActivity = family.LastActivityAt;
                string sessionKey = GatewaySessionPolicyMiddleware.BuildSessionKey(family.TenantCode, family.ActorId, family.SessionId);
                if (activityTracker.TryGetLastActivity(sessionKey, out var trackedActivity) && trackedActivity > effectiveLastActivity)
                {
                    effectiveLastActivity = trackedActivity;
                }

                if ((now - effectiveLastActivity) >= GatewaySessionPolicyMiddleware.MaxPrivilegedInactivity)
                {
                    return Denied(
                        StatusCodes.Status401Unauthorized,
                        "SESSION_INACTIVITY_TIMEOUT",
                        "Privileged session exceeded the 15-minute inactivity cut-off; new authentication is required.");
                }
            }
        }

        // Verify current grant and 1-second authority freshness against Kernel before issuing replacement credentials.
        var freshness = await authorityFreshness.VerifyAsync(
            family.TenantCode,
            family.ActorId,
            family.SessionId,
            cancellationToken,
            authenticatedAt: family.AuthenticatedAt).ConfigureAwait(false);

        if (!freshness.IsCurrent || freshness.IsRevoked || !freshness.HasActiveGrant)
        {
            if (freshness.IsRevoked)
            {
                lock (family.SyncRoot)
                {
                    RevokeFamilyLocked(family, clock.UtcNow, freshness.FailureCode ?? "AUTHORITY_REVOKED");
                }
            }

            return Denied(
                freshness.StatusCode,
                freshness.FailureCode ?? "AUTHORITY_REFRESH_DENIED",
                freshness.FailureDetail ?? "Revoked or stale authority cannot issue a fresh credential.");
        }

        // Atomically consume prior token and mint the rotated successor.
        lock (family.SyncRoot)
        {
            var commitNow = clock.UtcNow;
            if (tokenRecord.IsConsumed || family.IsRevoked)
            {
                RevokeFamilyLocked(family, commitNow, "REFRESH_TOKEN_REUSE_DETECTED");
                return Denied(
                    StatusCodes.Status401Unauthorized,
                    "REFRESH_FAMILY_REVOKED",
                    "Refresh credential reuse detected; the refresh family has been revoked and no replacement credential was issued.");
            }

            tokenRecord.MarkConsumed(commitNow);
            family.LastActivityAt = commitNow;

            string sessionKey = GatewaySessionPolicyMiddleware.BuildSessionKey(family.TenantCode, family.ActorId, family.SessionId);
            activityTracker.RecordActivity(sessionKey, commitNow);

            var pair = MintTokenForFamily(family, commitNow);
            return new RefreshTokenRotationResult(true, StatusCodes.Status200OK, Pair: pair);
        }
    }

    public bool RevokeFamily(string familyId, string reason)
    {
        if (string.IsNullOrWhiteSpace(familyId) || !_families.TryGetValue(familyId.Trim(), out var family))
        {
            return false;
        }

        lock (family.SyncRoot)
        {
            RevokeFamilyLocked(family, clock.UtcNow, reason);
            return true;
        }
    }

    public bool RevokeFamilyForCaller(string familyId, string tenantId, string actorId, string reason)
    {
        if (string.IsNullOrWhiteSpace(familyId)
            || string.IsNullOrWhiteSpace(tenantId)
            || string.IsNullOrWhiteSpace(actorId)
            || !_families.TryGetValue(familyId.Trim(), out var family))
        {
            return false;
        }

        if (!string.Equals(family.TenantCode, tenantId.Trim(), StringComparison.Ordinal)
            || !string.Equals(family.ActorId, actorId.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        lock (family.SyncRoot)
        {
            RevokeFamilyLocked(family, clock.UtcNow, reason);
            return true;
        }
    }

    public int RevokeActor(string tenantId, string actorId, string reason)
    {
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(actorId))
        {
            return 0;
        }

        string normTenant = tenantId.Trim();
        string normActor = actorId.Trim();
        var now = clock.UtcNow;
        int count = 0;

        foreach (var family in _families.Values)
        {
            if (string.Equals(family.TenantCode, normTenant, StringComparison.Ordinal)
                && string.Equals(family.ActorId, normActor, StringComparison.Ordinal))
            {
                lock (family.SyncRoot)
                {
                    RevokeFamilyLocked(family, now, reason);
                    count++;
                }
            }
        }

        authorityFreshness.RecordRevocation(normTenant, normActor, null, now, reason);
        return count;
    }

    public bool IsFamilyRevoked(string familyId) =>
        !string.IsNullOrWhiteSpace(familyId)
        && _families.TryGetValue(familyId.Trim(), out var family)
        && family.IsRevoked;

    private void RevokeFamilyLocked(RefreshFamilyState family, DateTimeOffset now, string reason)
    {
        if (!family.IsRevoked)
        {
            family.IsRevoked = true;
            family.RevokedAt = now;
            family.RevocationReason = reason;
        }

        _logger.LogWarning(
            "SecurityEvent=RefreshFamilyRevoked FamilyId={FamilyId} TenantId={TenantId} ActorId={ActorId} SessionId={SessionId} RevokedAt={RevokedAt:O} Reason={Reason}",
            family.FamilyId,
            family.TenantCode,
            family.ActorId,
            family.SessionId,
            now.ToUniversalTime(),
            reason);

        authorityFreshness.RecordRevocation(family.TenantCode, family.ActorId, family.SessionId, now, reason);
    }

    private RefreshTokenPair MintTokenForFamily(RefreshFamilyState family, DateTimeOffset now)
    {
        int generation = ++family.CurrentGeneration;
        string rawToken = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        string hash = HmacSigner.ComputeSha256Hash(rawToken);

        DateTimeOffset accessExpiresAt = now.Add(GatewaySessionPolicyMiddleware.MaxAccessTokenLifetime);
        if (family.IsPrivileged)
        {
            var absoluteCeiling = family.AuthenticatedAt.Add(GatewaySessionPolicyMiddleware.MaxPrivilegedSessionDuration);
            if (absoluteCeiling < accessExpiresAt)
            {
                accessExpiresAt = absoluteCeiling;
            }
        }

        DateTimeOffset refreshExpiresAt = family.ExpiresAt;
        var record = new RefreshTokenRecord(hash, family.FamilyId, generation, refreshExpiresAt);
        _tokensByHash[hash] = record;

        return new RefreshTokenPair(rawToken, family.FamilyId, generation, accessExpiresAt, refreshExpiresAt);
    }

    private static RefreshTokenRotationResult Denied(int statusCode, string code, string detail) =>
        new(false, statusCode, code, detail);

    private sealed class RefreshFamilyState(
        string familyId,
        string actorId,
        string tenantId,
        string clientId,
        string sessionId,
        bool isPrivileged,
        bool hasMfa,
        DateTimeOffset authenticatedAt,
        DateTimeOffset lastActivityAt,
        DateTimeOffset expiresAt)
    {
        public object SyncRoot { get; } = new();
        public string FamilyId { get; } = familyId;
        public string ActorId { get; } = actorId;
        public string TenantCode { get; } = tenantId;
        public string ClientId { get; } = clientId;
        public string SessionId { get; } = sessionId;
        public bool IsPrivileged { get; } = isPrivileged;
        public bool HasMfa { get; } = hasMfa;
        public DateTimeOffset AuthenticatedAt { get; } = authenticatedAt;
        public DateTimeOffset LastActivityAt { get; set; } = lastActivityAt;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public int CurrentGeneration { get; set; }
        public bool IsRevoked { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
        public string? RevocationReason { get; set; }
    }

    private sealed class RefreshTokenRecord(string tokenHash, string familyId, int generation, DateTimeOffset expiresAt)
    {
        public string TokenHash { get; } = tokenHash;
        public string FamilyId { get; } = familyId;
        public int Generation { get; } = generation;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public bool IsConsumed { get; private set; }
        public DateTimeOffset? ConsumedAt { get; private set; }

        public void MarkConsumed(DateTimeOffset at)
        {
            IsConsumed = true;
            ConsumedAt = at;
        }
    }
}
