using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Api;

/// <summary>
/// Real-time Kernel authority freshness probe consumed by the API gateway to enforce the 1-second revocation
/// deadline and fail-closed stale-authority boundary (PLAT-FEAT-701, CORE-FEAT-731).
/// </summary>
public static class KernelAuthorityFreshnessEndpoints
{
    /// <summary>Relative route under <c>/api/v1/kernel</c> for gateway authority freshness probes.</summary>
    public const string RelativePath = "/authority/freshness";

    /// <summary>Full route path for gateway authority freshness probes.</summary>
    public const string FullPath = KernelApiEndpointRouteBuilderExtensions.RoutePrefix + RelativePath;

    /// <summary>Maximum allowed age of an authority decision before protected operations fail closed.</summary>
    public static readonly TimeSpan MaxFreshnessAge = TimeSpan.FromSeconds(1);

    /// <summary>Maps the internal gateway authority freshness endpoint under the kernel route group.</summary>
    public static RouteGroupBuilder MapKernelAuthorityFreshness(this RouteGroupBuilder kernel)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var group = kernel.MapGroup(string.Empty).AddEndpointFilter<KernelTenantFilter>();
        group.MapGet(RelativePath, GetFreshnessAsync)
            .WithName("KernelGetAuthorityFreshness")
            .WithSummary("Internal gateway probe verifying whether an actor holds a current, non-revoked grant.")
            .Produces<KernelAuthorityFreshnessResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ExcludeFromDescription();

        kernel.MapKernelAuthorityControl();

        return kernel;
    }

    /// <summary>
    /// Returns a fail-closed <c>503 Service Unavailable</c> problem when the request carries a signed
    /// <c>X-Authority-Checked-At</c> timestamp older than <see cref="MaxFreshnessAge"/> relative to
    /// <paramref name="now"/>, revealing zero protected metadata.
    /// </summary>
    internal static IResult? RequireFreshAuthorityIfPresent(HttpContext context, DateTimeOffset now)
    {
        var principal = CallerScope.Principal(context);
        if (principal?.SmartLaunch is not { AuthorityCheckedAt: not null } smart)
        {
            return null;
        }

        if (!smart.IsAuthorityFresh(now, MaxFreshnessAge))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Authority freshness bound exceeded",
                detail: "Current grant state could not be confirmed within the 1-second freshness bound.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "K.Authority.FreshnessExceeded",
                });
        }

        return null;
    }

    internal static async Task<Results<Ok<KernelAuthorityFreshnessResponse>, ProblemHttpResult>> GetFreshnessAsync(
        [FromQuery(Name = "actor_id")] string? actorId,
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "session_id")] string? sessionId,
        [FromQuery(Name = "authenticated_at")] DateTimeOffset? authenticatedAt,
        HttpContext context,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayAuthorityProbe(context))
        {
            return KernelProblems.NotVisible(
                "The internal authority freshness endpoint is restricted to svc:gateway-authority.");
        }

        if (string.IsNullOrWhiteSpace(actorId))
        {
            return KernelProblems.BadRequest(
                "Missing actor_id",
                "Query parameter 'actor_id' is required.");
        }

        var reader = context.RequestServices.GetService<IKernelTrustReader>();
        if (reader is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Authority reader unavailable",
                detail: "Kernel trust reader is not available to confirm current grant state.");
        }

        var tenant = KernelRequestTenant.Get(context);
        var now = clock.UtcNow;
        string normalizedActorId = actorId.Trim();

        bool isRevoked = false;
        string? revocationReason = null;
        DateTimeOffset? controlPlaneRevokedAt = null;
        var controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is not null)
        {
            var revocation = await controlPlane
                .CheckRevocationAsync(tenant, normalizedActorId, sessionId, now, authenticatedAt, cancellationToken)
                .ConfigureAwait(false);
            if (revocation.IsRevoked)
            {
                isRevoked = true;
                revocationReason = revocation.Reason;
                controlPlaneRevokedAt = revocation.RevokedAt;
            }
        }

        var grants = await reader.ListGrantsAsync(
            tenant,
            new KernelGrantQuery(
                ValidAt: now,
                KnownAt: now,
                GranteeId: normalizedActorId,
                IncludeInactive: true),
            cancellationToken).ConfigureAwait(false);

        string? normalizedStudyId = string.IsNullOrWhiteSpace(studyId) ? null : studyId.Trim();
        var scopedGrants = normalizedStudyId is null
            ? grants
            : grants.Where(g => CoversStudy(g, normalizedStudyId)).ToList();

        var activeGrants = scopedGrants.Where(static g => g.InEffect && !g.Revoked).ToList();
        DateTimeOffset? latestRevokedAt = scopedGrants
            .Where(static g => g.Revoked && g.ValidTo.HasValue)
            .Select(static g => g.ValidTo)
            .Max();

        if (controlPlaneRevokedAt.HasValue && (!latestRevokedAt.HasValue || controlPlaneRevokedAt.Value > latestRevokedAt.Value))
        {
            latestRevokedAt = controlPlaneRevokedAt;
        }

        var activeGrantRefs = activeGrants
            .Select(static g => NodeRef.For(g.GrantId, g.VersionIndex).ToString())
            .ToArray();

        return TypedResults.Ok(new KernelAuthorityFreshnessResponse(
            ActorId: normalizedActorId,
            TenantId: tenant.ToString(),
            HasActiveGrant: !isRevoked && activeGrants.Count > 0,
            ActiveGrantCount: isRevoked ? 0 : activeGrants.Count,
            ActiveGrantRefs: isRevoked ? Array.Empty<string>() : activeGrantRefs,
            LatestRevokedAt: latestRevokedAt,
            EvaluatedAt: now,
            IsRevoked: isRevoked,
            RevocationReason: revocationReason));
    }

    private static bool CoversStudy(KernelGrantReadModel grant, string studyKey)
    {
        if (grant.ScopeLevel == ScopeLevel.Tenant)
        {
            return true;
        }

        if (Guid.TryParse(studyKey, out var studyGuid) && grant.StudyId == StudyId.FromGuid(studyGuid))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(grant.StudyCode)
            && string.Equals(grant.StudyCode, studyKey, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVerifiedGatewayAuthorityProbe(HttpContext context)
    {
        if (context.Items[GatewayAuthenticationHandler.PrincipalItemKey] is not Principal principal)
        {
            return false;
        }

        return string.Equals(principal.UserId, TrustOperators.GatewayAuthorityProbe.Id, StringComparison.Ordinal)
            && principal.Roles.Any(static r => string.Equals(r, "service", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Authoritative grant freshness snapshot returned to the API gateway by the Clinical Kernel.</summary>
public sealed record KernelAuthorityFreshnessResponse(
    [property: JsonPropertyName("actor_id")] string ActorId,
    [property: JsonPropertyName("tenant_id")] string TenantId,
    [property: JsonPropertyName("has_active_grant")] bool HasActiveGrant,
    [property: JsonPropertyName("active_grant_count")] int ActiveGrantCount,
    [property: JsonPropertyName("active_grant_refs")] IReadOnlyList<string> ActiveGrantRefs,
    [property: JsonPropertyName("latest_revoked_at")] DateTimeOffset? LatestRevokedAt,
    [property: JsonPropertyName("evaluated_at")] DateTimeOffset EvaluatedAt,
    [property: JsonPropertyName("is_revoked")] bool IsRevoked = false,
    [property: JsonPropertyName("revocation_reason")] string? RevocationReason = null);
