using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;

using Microsoft.AspNetCore.WebUtilities;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// HTTP-backed <see cref="IGxPAuthorityMutationPort"/> for split-host deployments where <c>KERNEL_SERVICE_URL</c>
/// is configured without co-located Kernel persistence. Dispatches <c>IssueGrant</c>, <c>DelegateGrant</c>, and
/// <c>RevokeGrant</c> against <c>/api/v1/kernel/grants</c> and fails closed on transport or authorization errors.
/// </summary>
public sealed class HttpKernelTrustAuthorityBridge(
    HttpClient client,
    IGxPClock clock) : IGxPAuthorityMutationPort
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly HttpClient _client = client ?? throw new ArgumentNullException(nameof(client));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <inheritdoc />
    public async Task<GxPDelegatorAuthorityCheck> VerifyDelegatorAuthorityAsync(
        GxPCallerContext caller,
        string capability,
        ClinicalStudyId? studyId,
        ClinicalSiteId? siteId,
        string? scopeKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId) || caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(capability))
        {
            return new GxPDelegatorAuthorityCheck(IsAuthorized: false);
        }

        string path = QueryHelpers.AddQueryString(
            "/api/v1/kernel/grants",
            new Dictionary<string, string?>
            {
                ["grantee_id"] = caller.ActorId.Trim(),
                ["include_inactive"] = "false",
            });

        try
        {
            using HttpResponseMessage response = await _client.GetAsync(path, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new GxPDelegatorAuthorityCheck(IsAuthorized: false);
            }

            List<RemoteGrantDto>? grants = await response.Content
                .ReadFromJsonAsync<List<RemoteGrantDto>>(WireJson, cancellationToken)
                .ConfigureAwait(false);
            if (grants is null || grants.Count == 0)
            {
                return new GxPDelegatorAuthorityCheck(IsAuthorized: false);
            }

            string normalizedCap = capability.Trim();
            List<RemoteGrantDto> matching = grants
                .Where(g => MatchesGrant(g, normalizedCap, studyId, siteId, scopeKey))
                .ToList();

            RemoteGrantDto? delegable = matching.FirstOrDefault(static g => g.WithGrantOption);
            if (delegable is not null)
            {
                return new GxPDelegatorAuthorityCheck(true, delegable.GrantId, HasGrantOption: true);
            }

            bool holdsIssue = grants.Any(g => MatchesGrant(g, "grant.issue", studyId, siteId, scopeKey));
            return matching.Count > 0 && holdsIssue
                ? new GxPDelegatorAuthorityCheck(true, ParentGrantId: null, HasGrantOption: false)
                : new GxPDelegatorAuthorityCheck(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new GxPDelegatorAuthorityCheck(IsAuthorized: false);
        }
    }

    /// <inheritdoc />
    public async Task<GxPAuthorityMutationResult> GrantAsync(
        GxPAuthorityGrantRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        Guid grantId = request.PlannedGrantId is { } planned && planned != Guid.Empty
            ? planned
            : Guid.CreateVersion7();
        string idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? $"atlas-doa-grant:{grantId:D}"
            : request.IdempotencyKey.Trim();
        string endpoint = request.ParentGrantId is { } parent && parent != Guid.Empty
            ? $"/api/v1/kernel/grants/{parent:D}/delegate"
            : "/api/v1/kernel/grants";

        (string scopeLevel, Guid? scopeTargetId) = ResolveScope(request.StudyId, request.SiteId);
        var payload = new
        {
            grantee_id = request.AssigneeActorId.Trim(),
            grantee_kind = "Person",
            capability = request.Capability.Trim(),
            scope_level = scopeLevel,
            scope_target_id = scopeTargetId,
            valid_from = _clock.UtcNow,
            with_grant_option = request.WithGrantOption,
            grant_id = grantId,
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: WireJson),
        };
        message.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        message.Headers.TryAddWithoutValidation("X-Change-Reason", request.ReasonForChange.Trim());

        Stopwatch stopwatch = Stopwatch.StartNew();
        using HttpResponseMessage response = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);
        stopwatch.Stop();

        if (!response.IsSuccessStatusCode)
        {
            throw MapHttpError(response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }

        RemoteGrantDto? created = await response.Content
            .ReadFromJsonAsync<RemoteGrantDto>(WireJson, cancellationToken)
            .ConfigureAwait(false);
        Guid effectiveGrantId = created is { GrantId: { } returnedId } && returnedId != Guid.Empty
            ? returnedId
            : grantId;

        return new GxPAuthorityMutationResult(effectiveGrantId, EffectiveImmediately: true, stopwatch.Elapsed.TotalMilliseconds);
    }

    /// <inheritdoc />
    public async Task<GxPAuthorityMutationResult> RevokeAsync(
        GxPAuthorityRevokeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.KernelGrantId is not { } grantId || grantId == Guid.Empty)
        {
            throw new KeyNotFoundException("An active canonical KernelGrantId is required before revoking authority.");
        }

        string idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? $"atlas-doa-revoke:{grantId:D}"
            : request.IdempotencyKey.Trim();

        using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/kernel/grants/{grantId:D}/revoke")
        {
            Content = JsonContent.Create(new { effective_at = _clock.UtcNow }, options: WireJson),
        };
        message.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        message.Headers.TryAddWithoutValidation("X-Change-Reason", request.ReasonForChange.Trim());

        Stopwatch stopwatch = Stopwatch.StartNew();
        using HttpResponseMessage response = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);
        stopwatch.Stop();

        if (!response.IsSuccessStatusCode)
        {
            throw MapHttpError(response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }

        return new GxPAuthorityMutationResult(grantId, EffectiveImmediately: true, stopwatch.Elapsed.TotalMilliseconds);
    }

    private static (string ScopeLevel, Guid? TargetId) ResolveScope(ClinicalStudyId? studyId, ClinicalSiteId? siteId)
    {
        if (siteId is { IsEmpty: false } s)
        {
            return ("study_site", s.Value);
        }

        if (studyId is { IsEmpty: false } st)
        {
            return ("study", st.Value);
        }

        return ("tenant", null);
    }

    private static bool MatchesGrant(
        RemoteGrantDto grant,
        string capability,
        ClinicalStudyId? studyId,
        ClinicalSiteId? siteId,
        string? scopeKey)
    {
        if (!grant.InEffect || grant.Revoked)
        {
            return false;
        }

        bool capMatches = string.Equals(grant.Capability, capability, StringComparison.OrdinalIgnoreCase)
            || string.Equals(grant.Capability, "*", StringComparison.Ordinal)
            || (grant.Capabilities?.Any(c =>
                string.Equals(c, capability, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "*", StringComparison.Ordinal)) ?? false);
        if (!capMatches)
        {
            return false;
        }

        if (string.Equals(grant.ScopeLevel, "tenant", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (studyId is { IsEmpty: false } st && grant.ScopeTargetId == st.Value)
        {
            return true;
        }

        if (siteId is { IsEmpty: false } s && grant.ScopeTargetId == s.Value)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(scopeKey)
            && (string.Equals(grant.StudyCode, scopeKey.Trim(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(grant.SiteCode, scopeKey.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static Exception MapHttpError(HttpStatusCode statusCode, string body) =>
        statusCode switch
        {
            HttpStatusCode.Forbidden => new UnauthorizedAccessException($"Kernel authority request denied: {body}"),
            HttpStatusCode.NotFound => new KeyNotFoundException($"Kernel grant not found: {body}"),
            HttpStatusCode.Conflict => new InvalidOperationException($"Kernel authority conflict: {body}"),
            _ => new InvalidOperationException($"Kernel authority HTTP call failed ({(int)statusCode}): {body}"),
        };

    private sealed record RemoteGrantDto(
        Guid GrantId,
        string? Capability,
        IReadOnlyList<string>? Capabilities,
        string? ScopeLevel,
        Guid? ScopeTargetId,
        string? StudyCode,
        string? SiteCode,
        bool WithGrantOption,
        bool InEffect,
        bool Revoked);
}
