using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Gateway;

/// <summary>
/// Configuration controlling Gateway cross-host Kernel authority freshness checks (PLAT-FEAT-701).
/// </summary>
public sealed class GatewayAuthorityFreshnessOptions
{
    /// <summary>When true, every tenant-scoped proxied route verifies current Kernel grant state within 1 second.</summary>
    public bool EnforceAllTenantRoutes { get; set; }

    /// <summary>When true, privileged roles must always present MFA and session timestamps even in Development.</summary>
    public bool EnforceStrictPrivilegedSessions { get; set; }
}

/// <summary>Outcome of a real-time Kernel authority freshness check at the gateway edge.</summary>
public sealed record AuthorityFreshnessDecision(
    bool IsCurrent,
    bool IsRevoked,
    bool HasActiveGrant,
    DateTimeOffset EvaluatedAt,
    int StatusCode = StatusCodes.Status200OK,
    string? FailureCode = null,
    string? FailureDetail = null);

/// <summary>
/// Verifies current grant and revocation state against the Clinical Kernel within a strict 1-second freshness bound,
/// failing closed whenever currency cannot be established and immediately honoring any known revocation (PLAT-FEAT-701).
/// </summary>
public interface IAuthorityFreshnessService
{
    /// <summary>Returns true when a revocation has already been recorded for the actor or session at or before <paramref name="now"/>.</summary>
    bool IsKnownRevoked(string? tenantId, string actorId, string? sessionId, DateTimeOffset now);

    /// <summary>Verifies that <paramref name="actorId"/> holds an active, non-revoked grant in <paramref name="tenantId"/> within 1 second.</summary>
    ValueTask<AuthorityFreshnessDecision> VerifyAsync(
        string tenantId,
        string actorId,
        string? sessionId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Records an immediately binding local revocation decision for an actor or session.</summary>
    void RecordRevocation(string tenantId, string actorId, string? sessionId, DateTimeOffset revokedAt, string reason);

    /// <summary>Evicts cached positive authority state for <paramref name="tenantId"/> and <paramref name="actorId"/>.</summary>
    void Evict(string tenantId, string actorId);
}

/// <summary>
/// HTTP-backed <see cref="IAuthorityFreshnessService"/> querying <c>GET /api/v1/kernel/authority/freshness</c>
/// with <see cref="TrustOperators.GatewayAuthorityProbe"/> and a strict 1-second freshness ceiling via <see cref="IClock"/>.
/// </summary>
public sealed class GatewayAuthorityFreshnessService(
    IHttpClientFactory httpClientFactory,
    IOptions<GatewaySigningOptions> signingOptions,
    IClock clock) : IAuthorityFreshnessService
{
    /// <summary>Named <see cref="HttpClient"/> configured with a 1-second timeout to the Kernel host.</summary>
    public const string HttpClientName = "KernelAuthorityFreshness";

    /// <summary>Internal Kernel authority freshness endpoint path.</summary>
    public const string FreshnessEndpointPath = "/api/v1/kernel/authority/freshness";

    /// <summary>Maximum allowed freshness window for cached or upstream authority evaluations (PLAT-FEAT-701).</summary>
    public static readonly TimeSpan FreshnessBound = TimeSpan.FromSeconds(1);

    private static readonly IReadOnlyList<string> ProbeRoles = ["service"];

    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RevocationRecord> _actorRevocations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RevocationRecord> _sessionRevocations = new(StringComparer.Ordinal);

    public bool IsKnownRevoked(string? tenantId, string actorId, string? sessionId, DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(sessionId)
            && _sessionRevocations.TryGetValue(sessionId.Trim(), out var sessionRev)
            && sessionRev.RevokedAt <= now)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(tenantId)
            && !string.IsNullOrWhiteSpace(actorId)
            && _actorRevocations.TryGetValue(ActorKey(tenantId, actorId), out var actorRev)
            && actorRev.RevokedAt <= now)
        {
            return true;
        }

        return false;
    }

    public async ValueTask<AuthorityFreshnessDecision> VerifyAsync(
        string tenantId,
        string actorId,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(actorId))
        {
            return FailClosed(now, StatusCodes.Status403Forbidden, "K.Authority.MissingScope", "Tenant and actor identity are required to confirm authority.");
        }

        string normalizedTenant = tenantId.Trim();
        string normalizedActor = actorId.Trim();

        // An available decision already indicating revocation is binding immediately (PLAT-FEAT-701).
        if (IsKnownRevoked(normalizedTenant, normalizedActor, sessionId, now))
        {
            return new AuthorityFreshnessDecision(
                IsCurrent: true,
                IsRevoked: true,
                HasActiveGrant: false,
                EvaluatedAt: now,
                StatusCode: StatusCodes.Status403Forbidden,
                FailureCode: "K.Authority.Revoked",
                FailureDetail: "Authority or session has been revoked.");
        }

        string key = ActorKey(normalizedTenant, normalizedActor);
        if (_cache.TryGetValue(key, out var cached) && now >= cached.EvaluatedAt && (now - cached.EvaluatedAt) < FreshnessBound)
        {
            return cached.Decision;
        }

        byte[] secretBytes = signingOptions.Value.GetSecretBytes();
        if (secretBytes.Length == 0)
        {
            return FailClosed(now, StatusCodes.Status503ServiceUnavailable, "K.Authority.FreshnessUnavailable", "Gateway signing secret is not configured.");
        }

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            string url = $"{FreshnessEndpointPath}?actor_id={Uri.EscapeDataString(normalizedActor)}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);

            var probeIdentity = new GatewayIdentity(
                UserId: TrustOperators.GatewayAuthorityProbe.Id,
                Roles: ProbeRoles,
                SiteIds: [],
                TenantId: normalizedTenant);

            foreach (var (name, value) in probeIdentity.ToSignedHeaders(now, secretBytes))
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(FreshnessBound);

            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return FailClosed(
                    clock.UtcNow,
                    StatusCodes.Status503ServiceUnavailable,
                    "K.Authority.FreshnessUnavailable",
                    "Current grant state could not be confirmed within the 1-second freshness bound.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            var root = document.RootElement;

            if (!root.TryGetProperty("has_active_grant", out var hasGrantEl)
                || (hasGrantEl.ValueKind != JsonValueKind.True && hasGrantEl.ValueKind != JsonValueKind.False)
                || !root.TryGetProperty("evaluated_at", out var evalEl)
                || evalEl.ValueKind != JsonValueKind.String
                || !SmartLaunchContext.TryParseTimestamp(evalEl.GetString(), out var evaluatedAt)
                || evaluatedAt is null)
            {
                return FailClosed(
                    clock.UtcNow,
                    StatusCodes.Status503ServiceUnavailable,
                    "K.Authority.FreshnessMalformed",
                    "Authority freshness response was malformed; failing closed.");
            }

            var completedAt = clock.UtcNow;
            var age = (completedAt - evaluatedAt.Value).Duration();
            if (age > FreshnessBound)
            {
                return FailClosed(
                    completedAt,
                    StatusCodes.Status503ServiceUnavailable,
                    "K.Authority.FreshnessExceeded",
                    "Authority assessment exceeded the 1-second freshness bound; failing closed.");
            }

            bool hasActiveGrant = hasGrantEl.GetBoolean();
            if (!hasActiveGrant)
            {
                var denied = new AuthorityFreshnessDecision(
                    IsCurrent: true,
                    IsRevoked: true,
                    HasActiveGrant: false,
                    EvaluatedAt: evaluatedAt.Value,
                    StatusCode: StatusCodes.Status403Forbidden,
                    FailureCode: "K.Authority.GrantRevoked",
                    FailureDetail: "Caller does not hold an active, non-revoked grant.");
                _cache.TryRemove(key, out _);
                return denied;
            }

            var permitted = new AuthorityFreshnessDecision(
                IsCurrent: true,
                IsRevoked: false,
                HasActiveGrant: true,
                EvaluatedAt: evaluatedAt.Value);
            _cache[key] = new CacheEntry(permitted, evaluatedAt.Value);
            return permitted;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return FailClosed(
                clock.UtcNow,
                StatusCodes.Status503ServiceUnavailable,
                "K.Authority.FreshnessUnavailable",
                "Current grant state could not be confirmed within the 1-second freshness bound.");
        }
    }

    public void RecordRevocation(string tenantId, string actorId, string? sessionId, DateTimeOffset revokedAt, string reason)
    {
        var record = new RevocationRecord(revokedAt.ToUniversalTime(), reason);
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            _sessionRevocations[sessionId.Trim()] = record;
        }

        if (!string.IsNullOrWhiteSpace(tenantId) && !string.IsNullOrWhiteSpace(actorId))
        {
            string key = ActorKey(tenantId, actorId);
            _actorRevocations[key] = record;
            _cache.TryRemove(key, out _);
        }
    }

    public void Evict(string tenantId, string actorId)
    {
        if (!string.IsNullOrWhiteSpace(tenantId) && !string.IsNullOrWhiteSpace(actorId))
        {
            _cache.TryRemove(ActorKey(tenantId, actorId), out _);
        }
    }

    private static string ActorKey(string tenantId, string actorId) =>
        $"{tenantId.Trim()}|{actorId.Trim()}";

    private static AuthorityFreshnessDecision FailClosed(
        DateTimeOffset evaluatedAt,
        int statusCode,
        string code,
        string detail) =>
        new(
            IsCurrent: false,
            IsRevoked: false,
            HasActiveGrant: false,
            EvaluatedAt: evaluatedAt,
            StatusCode: statusCode,
            FailureCode: code,
            FailureDetail: detail);

    private readonly record struct CacheEntry(AuthorityFreshnessDecision Decision, DateTimeOffset EvaluatedAt);

    private readonly record struct RevocationRecord(DateTimeOffset RevokedAt, string Reason);
}
