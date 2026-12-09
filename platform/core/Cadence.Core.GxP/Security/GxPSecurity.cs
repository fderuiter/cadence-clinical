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
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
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
public sealed record GxPCallerContext(
    string ActorId,
    ClinicalTenantId TenantId,
    IReadOnlySet<string> Roles,
    IReadOnlySet<string> AssignedSites,
    IReadOnlySet<string> AssignedStudies,
    bool IsParticipant,
    string? ParticipantSubject,
    string? DisplayName = null);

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
            participantSubject);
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
    IKernelTrustReader? trustReader = null) : IGxPAuthorityEvaluator
{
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
        bool isRestrictedBlinding = restrictedHumanOnly || IsRestrictedBlindingCapability(capability);
        if (isRestrictedBlinding
            && (caller.IsParticipant
                || IsOrdinaryProductServiceIdentity(caller)
                || (restrictedHumanOnly && string.IsNullOrWhiteSpace(scopeKey))))
        {
            return false;
        }

        if (_store.IsRevoked(caller.TenantId, caller.ActorId, capability, scopeKey))
        {
            return false;
        }

        if (_store.HasGrant(caller.TenantId, caller.ActorId, capability, scopeKey))
        {
            return true;
        }

        if (_trustReader is null)
        {
            return false;
        }

        DateTimeOffset now = _clock?.UtcNow ?? Cadence.Kernel.Time.SystemClock.Instance.UtcNow;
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

        return grants.Any(grant => MatchesGrant(grant, capability, scopeKey, restrictedHumanOnly: isRestrictedBlinding));
    }

    private static bool IsRestrictedBlindingCapability(string capability)
    {
        string trimmed = capability.Trim();
        return ExplicitHumanStudyGrantOnlyCapabilities.Contains(trimmed)
            || trimmed.StartsWith("allocate.unblind.", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("allocate.treatment_arm.", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("allocate.blinding_key.", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsOrdinaryProductServiceIdentity(GxPCallerContext caller)
    {
        string actor = caller.ActorId.Trim();
        if (string.Equals(actor, "system", StringComparison.OrdinalIgnoreCase)
            || actor.StartsWith("svc:", StringComparison.OrdinalIgnoreCase)
            || actor.StartsWith("service:", StringComparison.OrdinalIgnoreCase)
            || actor.StartsWith("service-", StringComparison.OrdinalIgnoreCase)
            || actor.StartsWith("system:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return caller.Roles.Any(static role =>
            !string.IsNullOrWhiteSpace(role)
            && (ServiceIdentityRoles.Contains(role)
                || role.EndsWith("_service", StringComparison.OrdinalIgnoreCase)
                || role.EndsWith("-service", StringComparison.OrdinalIgnoreCase)));
    }

    private static bool MatchesGrant(
        KernelGrantReadModel grant,
        string capability,
        string? scopeKey,
        bool restrictedHumanOnly)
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

/// <summary>Endpoint metadata recording the GxP capability enforced by <c>RequireGxPCapability</c> (K-AUTH-1).</summary>
/// <param name="Capability">Required GxP capability token.</param>
public sealed record GxPCapabilityMetadata(string Capability);

/// <summary>Endpoint filter extensions enforcing fail-closed GxP capability checks on Minimal API routes.</summary>
public static class GxPEndpointExtensions
{
    /// <summary>Requires the caller to be authenticated, tenant-scoped, and authorized for <paramref name="capability"/>.</summary>
    /// <param name="builder">Route handler builder.</param>
    /// <param name="capability">Required GxP capability token.</param>
    public static RouteHandlerBuilder RequireGxPCapability(this RouteHandlerBuilder builder, string capability)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        return builder
            .RequireTenantScope()
            .WithMetadata(new GxPCapabilityMetadata(capability))
            .AddEndpointFilter(new GxPCapabilityEndpointFilter(capability, scopeKeyResolver: null));
    }

    /// <summary>Requires the caller to be authenticated, tenant-scoped, and authorized for <paramref name="capability"/> within the resolved scope.</summary>
    /// <param name="builder">Route handler builder.</param>
    /// <param name="capability">Required GxP capability token.</param>
    /// <param name="scopeKeyResolver">Resolves the target study or site scope key from the invocation context.</param>
    public static RouteHandlerBuilder RequireGxPCapability(
        this RouteHandlerBuilder builder,
        string capability,
        Func<EndpointFilterInvocationContext, string?> scopeKeyResolver)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        ArgumentNullException.ThrowIfNull(scopeKeyResolver);
        return builder
            .RequireTenantScope()
            .WithMetadata(new GxPCapabilityMetadata(capability))
            .AddEndpointFilter(new GxPCapabilityEndpointFilter(capability, scopeKeyResolver));
    }

    /// <summary>Requires all routes in <paramref name="group"/> to be authenticated, tenant-scoped, and authorized for <paramref name="capability"/>.</summary>
    /// <param name="group">Route group builder.</param>
    /// <param name="capability">Required GxP capability token.</param>
    public static RouteGroupBuilder RequireGxPCapability(this RouteGroupBuilder group, string capability)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        return group
            .RequireTenantScope()
            .WithMetadata(new GxPCapabilityMetadata(capability))
            .AddEndpointFilter(new GxPCapabilityEndpointFilter(capability, scopeKeyResolver: null));
    }

    private sealed class GxPCapabilityEndpointFilter(
        string capability,
        Func<EndpointFilterInvocationContext, string?>? scopeKeyResolver) : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            if (ClinicalScopeGuard.ResolvePrincipal(context.HttpContext) is not null
                && context.HttpContext.RequestServices.GetService<ICurrentTenantAccessor>() is { } tenantAccessor
                && await tenantAccessor.GetCurrentTenantIdAsync(context.HttpContext.RequestAborted).ConfigureAwait(false) is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Caller does not carry an active tenant scope.");
            }

            var scopeGuard = context.HttpContext.RequestServices.GetRequiredService<IGxPScopeGuard>();
            var evaluator = context.HttpContext.RequestServices.GetRequiredService<IGxPAuthorityEvaluator>();
            GxPCallerContext caller = scopeGuard.ResolveCaller(context.HttpContext);
            if (string.IsNullOrWhiteSpace(caller.ActorId))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            if (caller.TenantId.IsEmpty)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Caller does not carry an active tenant scope.");
            }

            IReadOnlyList<string> scopeKeys = ResolveScopeKeys(context);
            bool authorized = await IsAuthorizedForScopesAsync(
                evaluator,
                caller,
                scopeKeys,
                context.HttpContext.RequestAborted).ConfigureAwait(false);
            if (!authorized)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: $"Caller is not authorized for GxP capability '{capability}'.");
            }

            return await next(context).ConfigureAwait(false);
        }

        private IReadOnlyList<string> ResolveScopeKeys(EndpointFilterInvocationContext context)
        {
            if (scopeKeyResolver is not null)
            {
                string? explicitScope = scopeKeyResolver(context);
                return string.IsNullOrWhiteSpace(explicitScope) ? [] : [explicitScope.Trim()];
            }

            return GxPCapabilityScopeResolver.ResolveScopeKeys(context);
        }

        private async Task<bool> IsAuthorizedForScopesAsync(
            IGxPAuthorityEvaluator evaluator,
            GxPCallerContext caller,
            IReadOnlyList<string> scopeKeys,
            CancellationToken cancellationToken)
        {
            if (scopeKeys.Count == 0)
            {
                return await evaluator
                    .IsAuthorizedAsync(caller, capability, scopeKey: null, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (scopeKeys.Count == 1)
            {
                return await evaluator
                    .IsAuthorizedAsync(caller, capability, scopeKeys[0], cancellationToken)
                    .ConfigureAwait(false);
            }

            foreach (string scopeKey in scopeKeys)
            {
                if (await evaluator.IsAuthorizedAsync(caller, capability, scopeKey, cancellationToken).ConfigureAwait(false))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
