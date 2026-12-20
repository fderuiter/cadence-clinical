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
using Cadence.Kernel.Authorization;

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

        List<RemoteGrantDto>? grants = await FetchActiveGrantsAsync(caller.ActorId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (grants is null || grants.Count == 0)
        {
            return new GxPDelegatorAuthorityCheck(IsAuthorized: false);
        }

        string normalizedCap = capability.Trim();
        List<RemoteGrantDto> matching = grants
            .Where(g => MatchesGrant(g, normalizedCap, studyId, siteId, scopeKey))
            .ToList();

        RemoteGrantDto? delegable = matching
            .OrderByDescending(static g => GetScopeSpecificity(g.ScopeLevel))
            .FirstOrDefault(static g => g.WithGrantOption);
        if (delegable is not null)
        {
            return new GxPDelegatorAuthorityCheck(true, delegable.GrantId, HasGrantOption: true);
        }

        bool holdsIssue = grants.Any(g => MatchesGrant(g, "grant.issue", studyId, siteId, scopeKey));
        return matching.Count > 0 && holdsIssue
            ? new GxPDelegatorAuthorityCheck(true, ParentGrantId: null, HasGrantOption: false)
            : new GxPDelegatorAuthorityCheck(false);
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
            study_id = request.StudyId is { IsEmpty: false } st ? st.Value : (Guid?)null,
            site_id = request.SiteId is { IsEmpty: false } s ? s.Value : (Guid?)null,
            valid_from = _clock.UtcNow,
            with_grant_option = request.WithGrantOption,
            grant_id = grantId,
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: WireJson),
        };
        message.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        message.Options.Set(GxPKernelRequestOptions.ChangeReason, request.ReasonForChange.Trim());

        Stopwatch stopwatch = Stopwatch.StartNew();
        using HttpResponseMessage response = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            stopwatch.Stop();
            throw MapHttpError(response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }

        RemoteGrantDto? created = await TryReadGrantDtoAsync(response, cancellationToken).ConfigureAwait(false);
        Guid effectiveGrantId = created is { GrantId: { } returnedId } && returnedId != Guid.Empty
            ? returnedId
            : grantId;
        bool responseActive = created is not null && created.InEffect && !created.Revoked;
        bool effectiveImmediately = responseActive
            && await VerifyLiveGrantStateAsync(request.AssigneeActorId.Trim(), effectiveGrantId, expectActive: true, cancellationToken)
                .ConfigureAwait(false);
        stopwatch.Stop();

        return new GxPAuthorityMutationResult(effectiveGrantId, effectiveImmediately, stopwatch.Elapsed.TotalMilliseconds);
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
        message.Options.Set(GxPKernelRequestOptions.ChangeReason, request.ReasonForChange.Trim());

        Stopwatch stopwatch = Stopwatch.StartNew();
        using HttpResponseMessage response = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            stopwatch.Stop();
            throw MapHttpError(response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }

        RemoteGrantDto? revoked = await TryReadGrantDtoAsync(response, cancellationToken).ConfigureAwait(false);
        bool responseRevoked = revoked is not null && (revoked.Revoked || !revoked.InEffect);
        bool effectiveImmediately = responseRevoked
            && await VerifyLiveGrantStateAsync(request.AssigneeActorId.Trim(), grantId, expectActive: false, cancellationToken)
                .ConfigureAwait(false);
        stopwatch.Stop();

        return new GxPAuthorityMutationResult(grantId, effectiveImmediately, stopwatch.Elapsed.TotalMilliseconds);
    }

    private async Task<List<RemoteGrantDto>?> FetchActiveGrantsAsync(
        string granteeId,
        CancellationToken cancellationToken)
    {
        string path = QueryHelpers.AddQueryString(
            "/api/v1/kernel/grants",
            new Dictionary<string, string?>
            {
                ["grantee_id"] = granteeId,
                ["include_inactive"] = "false",
            });

        try
        {
            using HttpResponseMessage response = await _client.GetAsync(path, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content
                .ReadFromJsonAsync<List<RemoteGrantDto>>(WireJson, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<bool> VerifyLiveGrantStateAsync(
        string granteeId,
        Guid grantId,
        bool expectActive,
        CancellationToken cancellationToken)
    {
        List<RemoteGrantDto>? activeGrants = await FetchActiveGrantsAsync(granteeId, cancellationToken)
            .ConfigureAwait(false);
        if (activeGrants is null)
        {
            return false;
        }

        bool isPresentAndActive = activeGrants.Any(g => g.GrantId == grantId && g.InEffect && !g.Revoked);
        return expectActive ? isPresentAndActive : !isPresentAndActive;
    }

    private static async Task<RemoteGrantDto?> TryReadGrantDtoAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content
                .ReadFromJsonAsync<RemoteGrantDto>(WireJson, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static (string ScopeLevel, Guid? TargetId) ResolveScope(ClinicalStudyId? studyId, ClinicalSiteId? siteId)
    {
        if (siteId is { IsEmpty: false } s)
        {
            return (nameof(ScopeLevel.StudySite), s.Value);
        }

        if (studyId is { IsEmpty: false } st)
        {
            return (nameof(ScopeLevel.Study), st.Value);
        }

        return (nameof(ScopeLevel.Tenant), null);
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

        ScopeLevel? parsedLevel = TryParseScopeLevel(grant.ScopeLevel);
        if (parsedLevel == ScopeLevel.Tenant)
        {
            return true;
        }

        if (studyId is { IsEmpty: false } st && parsedLevel == ScopeLevel.Study)
        {
            return grant.StudyId == st.Value || grant.ScopeTargetId == st.Value;
        }

        if (parsedLevel == ScopeLevel.StudySite)
        {
            // A site can serve several studies, so a site-level grant covers the request only for its own study.
            // A grant that names no study cannot be shown to cover a study-bound request, so it fails closed.
            if (siteId is not { IsEmpty: false } s)
            {
                return false;
            }

            if (studyId is { IsEmpty: false } requestedStudy && grant.StudyId != requestedStudy.Value)
            {
                return false;
            }

            return grant.StudySiteId == s.Value
                || grant.SiteId == s.Value
                || grant.ScopeTargetId == s.Value;
        }

        if (parsedLevel == ScopeLevel.StudyCountry)
        {
            // The bridge does not know the target site's country, so a country-limited grant never covers a
            // site or study request here; matching it on the study id or code would widen it to the whole study.
            return false;
        }

        if (!string.IsNullOrWhiteSpace(scopeKey))
        {
            string expected = scopeKey.Trim();
            return MatchesToken(grant.StudyCode, expected)
                || MatchesToken(grant.SiteCode, expected)
                || MatchesToken(grant.StudyId?.ToString("D"), expected)
                || MatchesToken(grant.SiteId?.ToString("D"), expected)
                || MatchesToken(grant.StudySiteId?.ToString("D"), expected)
                || MatchesToken(grant.ScopeTargetId?.ToString("D"), expected);
        }

        return false;
    }

    private static ScopeLevel? TryParseScopeLevel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string normalized = raw.Trim();
        return Enum.TryParse(normalized, ignoreCase: true, out ScopeLevel parsed) && Enum.IsDefined(parsed)
            ? parsed
            : null;
    }

    private static int GetScopeSpecificity(string? scopeLevel) =>
        TryParseScopeLevel(scopeLevel) is { } parsed ? (int)parsed : -1;

    private static bool MatchesToken(string? candidate, string expected) =>
        !string.IsNullOrWhiteSpace(candidate)
        && string.Equals(candidate.Trim(), expected, StringComparison.OrdinalIgnoreCase);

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
        Guid? StudyId,
        string? StudyCode,
        Guid? SiteId,
        string? SiteCode,
        Guid? StudySiteId,
        bool WithGrantOption,
        bool InEffect,
        bool Revoked);
}
