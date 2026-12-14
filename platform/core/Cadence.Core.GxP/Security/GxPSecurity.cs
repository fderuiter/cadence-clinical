using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Security;

/// <summary>Resolved GxP caller identity and clinical scope context (K-SCOPE-1).</summary>
/// <param name="ActorId">Verified subject identifier for the authenticated caller.</param>
/// <param name="TenantId">Resolved strongly-typed tenant identifier.</param>
/// <param name="Roles">Normalized role codes held by the caller.</param>
/// <param name="AssignedSites">Site codes assigned to the caller.</param>
/// <param name="AssignedStudies">Study codes assigned to the caller (may contain <c>*</c>).</param>
/// <param name="IsParticipant">True when the caller is a clinical trial participant.</param>
/// <param name="ParticipantSubject">Optional participant subject identifier when <paramref name="IsParticipant"/> is true.</param>
/// <param name="DisplayName">Optional verified display name derived from authenticated identity or step-up signature claims.</param>
/// <param name="AuthorityCheckedAt">Optional HMAC-signed <c>X-Authority-Checked-At</c> freshness timestamp verified by the API gateway.</param>
/// <param name="SessionId">Optional HMAC-signed session identifier (<c>X-Session-Id</c>) for session-scoped revocation checks.</param>
/// <param name="AuthenticatedAt">Optional HMAC-signed authentication timestamp (<c>X-Auth-Time</c>) for actor-wide revocation bounds.</param>
public sealed record GxPCallerContext(
    string ActorId,
    ClinicalTenantId TenantId,
    IReadOnlySet<string> Roles,
    IReadOnlySet<string> AssignedSites,
    IReadOnlySet<string> AssignedStudies,
    bool IsParticipant,
    string? ParticipantSubject,
    string? DisplayName = null,
    DateTimeOffset? AuthorityCheckedAt = null,
    string? SessionId = null,
    DateTimeOffset? AuthenticatedAt = null);

/// <summary>Fail-closed caller resolution and study/site/participant scope guard (K-SCOPE-1).</summary>
public interface IGxPScopeGuard
{
    /// <summary>Resolves the verified <see cref="GxPCallerContext"/> from <paramref name="httpContext"/>.</summary>
    /// <param name="httpContext">Current HTTP request context.</param>
    /// <returns>The resolved caller context; unauthenticated contexts yield an empty <see cref="GxPCallerContext.ActorId"/>.</returns>
    GxPCallerContext ResolveCaller(HttpContext httpContext);

    /// <summary>Returns true when <paramref name="caller"/> is authorized to access <paramref name="studyCode"/>.</summary>
    /// <param name="caller">Resolved caller context.</param>
    /// <param name="studyCode">Target study code.</param>
    bool CanAccessStudy(GxPCallerContext caller, string studyCode);

    /// <summary>Returns true when <paramref name="caller"/> is authorized to access <paramref name="siteCode"/>.</summary>
    /// <param name="caller">Resolved caller context.</param>
    /// <param name="siteCode">Target site code.</param>
    bool CanAccessSite(GxPCallerContext caller, string siteCode);

    /// <summary>Returns true when <paramref name="caller"/> is authorized to access <paramref name="participantSubject"/>.</summary>
    /// <param name="caller">Resolved caller context.</param>
    /// <param name="participantSubject">Target participant subject identifier.</param>
    bool CanAccessParticipant(GxPCallerContext caller, string participantSubject);
}

/// <summary>Evaluates GxP capability authorization for a resolved caller and optional scope key (K-AUTH-1).</summary>
public interface IGxPAuthorityEvaluator
{
    /// <summary>Determines whether <paramref name="caller"/> holds <paramref name="capability"/> within <paramref name="scopeKey"/>.</summary>
    /// <param name="caller">Resolved caller context.</param>
    /// <param name="capability">Required capability token (e.g. <c>core.modules.read</c>).</param>
    /// <param name="scopeKey">Optional scope key (study or site code).</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    Task<bool> IsAuthorizedAsync(
        GxPCallerContext caller,
        string capability,
        string? scopeKey,
        CancellationToken cancellationToken);
}

/// <summary>Dynamic in-process authority store supporting live Delegation of Authority grants and revocations.</summary>
public interface IGxPAuthorityStore
{
    /// <summary>Grants <paramref name="capability"/> to <paramref name="actorId"/> within <paramref name="tenantId"/> and optional <paramref name="scopeKey"/>.</summary>
    void Grant(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null);

    /// <summary>Revokes <paramref name="capability"/> from <paramref name="actorId"/> within <paramref name="tenantId"/> and optional <paramref name="scopeKey"/>.</summary>
    void Revoke(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null);

    /// <summary>Returns true when an active grant exists for the given tenant, actor, capability, and optional scope.</summary>
    bool HasGrant(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null);

    /// <summary>Returns true when an explicit revocation exists for the given tenant, actor, capability, and optional scope.</summary>
    bool IsRevoked(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null);
}

internal sealed class InMemoryGxPAuthorityStore : IGxPAuthorityStore
{
    private readonly ConcurrentDictionary<string, bool> _entries = new(StringComparer.OrdinalIgnoreCase);

    public void Grant(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(capability))
        {
            return;
        }

        _entries[BuildKey(tenantId, actorId, capability, scopeKey)] = true;
    }

    public void Revoke(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(capability))
        {
            return;
        }

        _entries[BuildKey(tenantId, actorId, capability, scopeKey)] = false;
    }

    public bool HasGrant(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(capability))
        {
            return false;
        }

        if (IsRevoked(tenantId, actorId, capability, scopeKey))
        {
            return false;
        }

        if (_entries.TryGetValue(BuildKey(tenantId, actorId, capability, scopeKey), out bool scopedAllowed) && scopedAllowed)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(scopeKey)
            && _entries.TryGetValue(BuildKey(tenantId, actorId, capability, null), out bool tenantAllowed)
            && tenantAllowed)
        {
            return true;
        }

        return false;
    }

    public bool IsRevoked(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(capability))
        {
            return false;
        }

        if (_entries.TryGetValue(BuildKey(tenantId, actorId, capability, scopeKey), out bool scoped) && !scoped)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(scopeKey)
            && _entries.TryGetValue(BuildKey(tenantId, actorId, capability, null), out bool tenantWide)
            && !tenantWide;
    }

    private static string BuildKey(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey) =>
        $"{tenantId.Value:D}|{actorId.Trim()}|{capability.Trim()}|{(scopeKey ?? string.Empty).Trim()}";
}

internal sealed class DefaultGxPScopeGuard : IGxPScopeGuard
{
    private static readonly HashSet<string> EmptySet = new(StringComparer.OrdinalIgnoreCase);

    public GxPCallerContext ResolveCaller(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        Principal? principal = ClinicalScopeGuard.ResolvePrincipal(httpContext);
        if (principal is null || string.IsNullOrWhiteSpace(principal.UserId))
        {
            return new GxPCallerContext(
                string.Empty,
                new ClinicalTenantId(Guid.Empty),
                EmptySet,
                EmptySet,
                EmptySet,
                false,
                null);
        }

        var tenantAccessor = httpContext.RequestServices?.GetService<ICurrentTenantAccessor>();
        Guid tenantGuid = tenantAccessor is null
            ? StandaloneTenantModelExtensions.ParseOrEmpty(principal.TenantId)
            : tenantAccessor.GetCurrentTenantId().GetValueOrDefault();
        var roles = new HashSet<string>(principal.Roles, StringComparer.OrdinalIgnoreCase);
        var sites = new HashSet<string>(principal.AssignedSites, StringComparer.OrdinalIgnoreCase);
        var studies = new HashSet<string>(principal.AssignedStudies, StringComparer.OrdinalIgnoreCase);
        bool isParticipant = roles.Contains("participant") || roles.Contains("subject");
        string? participantSubject = isParticipant ? principal.UserId : null;

        return new GxPCallerContext(
            principal.UserId.Trim(),
            new ClinicalTenantId(tenantGuid),
            roles,
            sites,
            studies,
            isParticipant,
            participantSubject,
            DisplayName: null,
            AuthorityCheckedAt: principal.SmartLaunch?.AuthorityCheckedAt,
            SessionId: principal.SmartLaunch?.SessionId,
            AuthenticatedAt: principal.SmartLaunch?.AuthenticatedAt);
    }

    public bool CanAccessStudy(GxPCallerContext caller, string studyCode)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId) || caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(studyCode))
        {
            return false;
        }

        return caller.AssignedStudies.Contains("*") || caller.AssignedStudies.Contains(studyCode.Trim());
    }

    public bool CanAccessSite(GxPCallerContext caller, string siteCode)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId) || caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(siteCode))
        {
            return false;
        }

        if (caller.AssignedSites.Contains("*") || caller.AssignedSites.Contains(siteCode.Trim()))
        {
            return true;
        }

        return caller.AssignedSites.Count == 0
            && caller.AssignedStudies.Contains("*")
            && !caller.IsParticipant;
    }

    public bool CanAccessParticipant(GxPCallerContext caller, string participantSubject)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId) || caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(participantSubject))
        {
            return false;
        }

        if (caller.IsParticipant)
        {
            return string.Equals(caller.ParticipantSubject, participantSubject.Trim(), StringComparison.Ordinal);
        }

        return caller.AssignedStudies.Count > 0;
    }
}

internal sealed class DefaultGxPAuthorityEvaluator(
    IGxPAuthorityStore store,
    IGxPClock? clock = null,
    IKernelTrustReader? trustReader = null,
    IKernelAuthorityControlPlane? controlPlane = null) : IGxPAuthorityEvaluator
{
    internal static readonly TimeSpan MaxAuthorityFreshnessAge = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> ExplicitHumanStudyGrantOnlyCapabilities = new(StringComparer.OrdinalIgnoreCase)
    {
        "allocate.unblind.emergency",
        "allocate.unblind.evidence.read",
    };

    private static readonly HashSet<string> ServiceIdentityRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "SYSTEM_SERVICE",
        "etmf_service",
        "service",
        "cadence_folio_role",
        "cadence_atlas_role",
        "cadence_beacon_role",
        "cadence_workspace_role",
        "cadence_assure_role",
        "cadence_vigil_role",
        "cadence_blueprint_role",
        "cadence_lens_role",
    };

    private readonly IGxPAuthorityStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IGxPClock? _clock = clock;
    private readonly IKernelTrustReader? _trustReader = trustReader;
    private readonly IKernelAuthorityControlPlane? _controlPlane = controlPlane;

    public async Task<bool> IsAuthorizedAsync(
        GxPCallerContext caller,
        string capability,
        string? scopeKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || caller.TenantId.IsEmpty
            || string.IsNullOrWhiteSpace(capability))
        {
            return false;
        }

        bool restrictedHumanOnly = ExplicitHumanStudyGrantOnlyCapabilities.Contains(capability.Trim());
        if (restrictedHumanOnly && (caller.IsParticipant || IsServiceIdentity(caller) || string.IsNullOrWhiteSpace(scopeKey)))
        {
            return false;
        }

        DateTimeOffset now = _clock?.UtcNow ?? Cadence.Kernel.Time.SystemClock.Instance.UtcNow;

        // Fail closed when a gateway-signed X-Authority-Checked-At timestamp exceeds the 1-second freshness bound
        // (or is more than 250ms in the future) — never short-circuit on stale authority state (CORE-NFR-703).
        if (caller.AuthorityCheckedAt is { } checkedAt)
        {
            TimeSpan age = now - checkedAt;
            if (age < -SmartLaunchContext.MaxFutureClockSkew || age > MaxAuthorityFreshnessAge)
            {
                return false;
            }
        }

        try
        {
            if (_controlPlane is not null)
            {
                KernelRevocationCheckResult revocation = await _controlPlane
                    .CheckRevocationAsync(
                        new TenantId(caller.TenantId.Value),
                        caller.ActorId,
                        caller.SessionId,
                        now,
                        caller.AuthenticatedAt,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (revocation.IsRevoked)
                {
                    return false;
                }
            }

            if (_store.IsRevoked(caller.TenantId, caller.ActorId, capability, scopeKey))
            {
                return false;
            }

            if (_store.HasGrant(caller.TenantId, caller.ActorId, capability, scopeKey))
            {
                return true;
            }

            if (IsAuthorizedEtmfWebhookService(caller, capability))
            {
                return true;
            }

            if (_trustReader is null)
            {
                return false;
            }

            IReadOnlyList<KernelGrantReadModel> grants = await _trustReader
                .ListGrantsAsync(
                    new TenantId(caller.TenantId.Value),
                    new KernelGrantQuery(
                        ValidAt: now,
                        KnownAt: now,
                        GranteeId: caller.ActorId,
                        IncludeInactive: false),
                    cancellationToken)
                .ConfigureAwait(false);

            return grants.Any(grant => MatchesGrant(grant, capability, scopeKey, restrictedHumanOnly));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Fail closed whenever durable authority, revocation, or Kernel trust currency cannot be verified.
            return false;
        }
    }

    private static bool IsAuthorizedEtmfWebhookService(GxPCallerContext caller, string capability) =>
        !caller.IsParticipant
        && string.Equals(capability.Trim(), "atlas.webhooks.etmf", StringComparison.OrdinalIgnoreCase)
        && string.Equals(caller.ActorId.Trim(), "svc:etmf", StringComparison.OrdinalIgnoreCase)
        && caller.Roles.Contains("etmf_service");

    private static bool IsServiceIdentity(GxPCallerContext caller)
    {
        string actor = caller.ActorId.Trim();
        if (actor.StartsWith("svc:", StringComparison.OrdinalIgnoreCase)
            || actor.StartsWith("service:", StringComparison.OrdinalIgnoreCase)
            || actor.StartsWith("system:", StringComparison.OrdinalIgnoreCase)
            || string.Equals(actor, "system", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return caller.Roles.Any(r => ServiceIdentityRoles.Contains(r));
    }

    private static bool MatchesGrant(KernelGrantReadModel grant, string capability, string? scopeKey, bool restrictedHumanOnly)
    {
        if (!grant.InEffect || grant.Revoked)
        {
            return false;
        }

        bool capabilityMatches = restrictedHumanOnly
            ? string.Equals(grant.Capability, capability, StringComparison.OrdinalIgnoreCase)
                || grant.Capabilities.Any(c => string.Equals(c, capability, StringComparison.OrdinalIgnoreCase))
            : string.Equals(grant.Capability, capability, StringComparison.OrdinalIgnoreCase)
                || string.Equals(grant.Capability, "*", StringComparison.Ordinal)
                || grant.Capabilities.Any(c =>
                    string.Equals(c, capability, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c, "*", StringComparison.Ordinal));
        if (!capabilityMatches)
        {
            return false;
        }

        if (grant.ScopeLevel == ScopeLevel.Tenant)
        {
            return !restrictedHumanOnly;
        }

        if (string.IsNullOrWhiteSpace(scopeKey))
        {
            return false;
        }

        string normalizedScope = scopeKey.Trim();
        return MatchesScopeToken(grant.StudyCode, normalizedScope)
            || MatchesScopeToken(grant.SiteCode, normalizedScope)
            || MatchesScopeToken(grant.StudyId?.Value.ToString("D"), normalizedScope)
            || MatchesScopeToken(grant.SiteId?.Value.ToString("D"), normalizedScope)
            || MatchesScopeToken(grant.StudySiteId?.Value.ToString("D"), normalizedScope)
            || MatchesScopeToken(grant.ScopeTargetId?.ToString("D"), normalizedScope);
    }

    private static bool MatchesScopeToken(string? candidate, string expected) =>
        !string.IsNullOrWhiteSpace(candidate)
        && string.Equals(candidate.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}
