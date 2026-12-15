using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Gateway;

/// <summary>Result of querying the Kernel durable session-activity control plane.</summary>
public readonly record struct SessionActivityLookupResult(bool IsAvailable, DateTimeOffset? LastActivityAt);

/// <summary>
/// Stateless HTTP-backed <see cref="ISessionActivityTracker"/> delegating privileged session inactivity
/// watermarks to the Clinical Kernel control plane (<c>/api/v1/kernel/authority/sessions/activity</c>)
/// under a strict 1-second timeout and fail-closed semantics (CORE-NFR-703).
/// </summary>
public sealed class KernelSessionActivityTracker(
    IHttpClientFactory httpClientFactory,
    IOptions<GatewaySigningOptions> signingOptions,
    IClock clock,
    ILogger<KernelSessionActivityTracker>? logger = null) : ISessionActivityTracker
{
    /// <summary>Internal Kernel endpoint for reading and updating session activity watermarks.</summary>
    public const string ActivityEndpointPath = "/api/v1/kernel/authority/sessions/activity";

    /// <summary>Internal Kernel endpoint for clearing session activity watermarks.</summary>
    public const string ClearEndpointPath = "/api/v1/kernel/authority/sessions/activity/clear";

    private static readonly IReadOnlyList<string> ProbeRoles = ["service"];
    private readonly ILogger<KernelSessionActivityTracker> _logger = logger ?? NullLogger<KernelSessionActivityTracker>.Instance;

    public async ValueTask<SessionActivityLookupResult> GetLastActivityAsync(
        string tenantId,
        string sessionKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(sessionKey))
        {
            return new SessionActivityLookupResult(true, null);
        }

        byte[] secretBytes = signingOptions.Value.GetSecretBytes();
        if (secretBytes.Length == 0)
        {
            return new SessionActivityLookupResult(false, null);
        }

        try
        {
            HttpClient client = httpClientFactory.CreateClient(GatewayAuthorityFreshnessService.HttpClientName);
            string url = $"{ActivityEndpointPath}?session_key={Uri.EscapeDataString(sessionKey.Trim())}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            SignProbeRequest(request, tenantId.Trim(), clock.UtcNow, secretBytes);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(GatewayAuthorityFreshnessService.FreshnessBound);

            using HttpResponseMessage response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new SessionActivityLookupResult(false, null);
            }

            SessionActivityDto? dto = await response.Content
                .ReadFromJsonAsync<SessionActivityDto>(cancellationToken: timeoutCts.Token)
                .ConfigureAwait(false);
            return new SessionActivityLookupResult(true, dto?.LastActivityAt);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Kernel session activity lookup failed; failing closed.");
            return new SessionActivityLookupResult(false, null);
        }
    }

    public async ValueTask<bool> RecordActivityAsync(
        string tenantId,
        string sessionKey,
        string actorId,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(sessionKey))
        {
            return true;
        }

        byte[] secretBytes = signingOptions.Value.GetSecretBytes();
        if (secretBytes.Length == 0)
        {
            return false;
        }

        try
        {
            HttpClient client = httpClientFactory.CreateClient(GatewayAuthorityFreshnessService.HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, ActivityEndpointPath)
            {
                Content = JsonContent.Create(new
                {
                    session_key = sessionKey.Trim(),
                    actor_id = string.IsNullOrWhiteSpace(actorId) ? "unknown" : actorId.Trim(),
                    activity_at = at.ToUniversalTime(),
                }),
            };
            SignProbeRequest(request, tenantId.Trim(), clock.UtcNow, secretBytes);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(GatewayAuthorityFreshnessService.FreshnessBound);

            using HttpResponseMessage response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Kernel session activity update failed; failing closed.");
            return false;
        }
    }

    public async ValueTask<bool> ClearAsync(
        string tenantId,
        string sessionKey,
        DateTimeOffset clearedAt,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(sessionKey))
        {
            return true;
        }

        byte[] secretBytes = signingOptions.Value.GetSecretBytes();
        if (secretBytes.Length == 0)
        {
            return false;
        }

        try
        {
            HttpClient client = httpClientFactory.CreateClient(GatewayAuthorityFreshnessService.HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, ClearEndpointPath)
            {
                Content = JsonContent.Create(new
                {
                    session_key = sessionKey.Trim(),
                    cleared_at = clearedAt.ToUniversalTime(),
                }),
            };
            SignProbeRequest(request, tenantId.Trim(), clock.UtcNow, secretBytes);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(GatewayAuthorityFreshnessService.FreshnessBound);

            using HttpResponseMessage response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Kernel session activity clear failed.");
            return false;
        }
    }

    public bool TryGetLastActivity(string sessionKey, out DateTimeOffset lastActivityAt)
    {
        lastActivityAt = default;
        return false;
    }

    public void RecordActivity(string sessionKey, DateTimeOffset at)
    {
        // Sync overload is unused by durable middleware; callers should use RecordActivityAsync.
    }

    public void Clear(string sessionKey)
    {
        // Sync overload is unused by durable middleware; callers should use ClearAsync.
    }

    internal static void SignProbeRequest(HttpRequestMessage request, string tenantId, DateTimeOffset now, byte[] secretBytes)
    {
        var probeIdentity = new GatewayIdentity(
            UserId: TrustOperators.GatewayAuthorityProbe.Id,
            Roles: ProbeRoles,
            SiteIds: [],
            TenantId: tenantId);

        foreach (KeyValuePair<string, string> header in probeIdentity.ToSignedHeaders(now, secretBytes))
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
    }

    private sealed record SessionActivityDto(
        [property: JsonPropertyName("session_key")] string SessionKey,
        [property: JsonPropertyName("last_activity_at")] DateTimeOffset? LastActivityAt);
}
