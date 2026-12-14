using System;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Modules;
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
/// Internal Kernel control-plane endpoints restricted to <c>svc:gateway-authority</c> for durable
/// privileged session activity, actor/session revocations, and refresh-token family lifecycle
/// persistence (CORE-NFR-703).
/// </summary>
public static class KernelAuthorityControlEndpoints
{
    /// <summary>Relative route under <c>/api/v1/kernel</c> for durable session activity watermarks.</summary>
    public const string SessionActivityRelativePath = "/authority/sessions/activity";

    /// <summary>Relative route under <c>/api/v1/kernel</c> for clearing a session activity watermark.</summary>
    public const string ClearSessionActivityRelativePath = "/authority/sessions/activity/clear";

    /// <summary>Relative route under <c>/api/v1/kernel</c> for recording durable revocations.</summary>
    public const string RevocationsRelativePath = "/authority/revocations";

    /// <summary>Relative route under <c>/api/v1/kernel</c> for issuing a refresh-token family.</summary>
    public const string RefreshFamiliesRelativePath = "/authority/refresh-families";

    /// <summary>Relative route under <c>/api/v1/kernel</c> for atomic refresh-token rotation.</summary>
    public const string RotateRefreshRelativePath = "/authority/refresh-families/rotate";

    /// <summary>Relative route under <c>/api/v1/kernel</c> for revoking a single refresh family.</summary>
    public const string RevokeRefreshFamilyRelativePath = "/authority/refresh-families/revoke";

    /// <summary>Relative route under <c>/api/v1/kernel</c> for revoking all sessions/families for an actor.</summary>
    public const string RevokeActorRelativePath = "/authority/refresh-families/revoke-actor";

    /// <summary>Relative route under <c>/api/v1/kernel</c> for querying refresh family revocation status.</summary>
    public const string RefreshFamilyStatusRelativePath = "/authority/refresh-families/{familyId}/status";

    /// <summary>Maps the internal durable authority control-plane endpoints under the kernel route group.</summary>
    public static RouteGroupBuilder MapKernelAuthorityControl(this RouteGroupBuilder kernel)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        RouteGroupBuilder group = kernel.MapGroup(string.Empty).AddEndpointFilter<KernelTenantFilter>();

        group.MapGet(SessionActivityRelativePath, GetSessionActivityAsync)
            .WithName("KernelGetSessionActivity")
            .ExcludeFromDescription();

        group.MapPost(SessionActivityRelativePath, RecordSessionActivityAsync)
            .WithName("KernelRecordSessionActivity")
            .ExcludeFromDescription();

        group.MapPost(ClearSessionActivityRelativePath, ClearSessionActivityAsync)
            .WithName("KernelClearSessionActivity")
            .ExcludeFromDescription();

        group.MapPost(RevocationsRelativePath, RecordRevocationAsync)
            .WithName("KernelRecordAuthorityRevocation")
            .ExcludeFromDescription();

        group.MapPost(RefreshFamiliesRelativePath, IssueRefreshFamilyAsync)
            .WithName("KernelIssueRefreshFamily")
            .ExcludeFromDescription();

        group.MapPost(RotateRefreshRelativePath, RotateRefreshTokenAsync)
            .WithName("KernelRotateRefreshToken")
            .ExcludeFromDescription();

        group.MapPost(RevokeRefreshFamilyRelativePath, RevokeRefreshFamilyAsync)
            .WithName("KernelRevokeRefreshFamily")
            .ExcludeFromDescription();

        group.MapPost(RevokeActorRelativePath, RevokeActorAsync)
            .WithName("KernelRevokeActorAuthority")
            .ExcludeFromDescription();

        group.MapGet(RefreshFamilyStatusRelativePath, GetRefreshFamilyStatusAsync)
            .WithName("KernelGetRefreshFamilyStatus")
            .ExcludeFromDescription();

        return kernel;
    }

    private static async Task<Results<Ok<KernelSessionActivityResponse>, ProblemHttpResult>> GetSessionActivityAsync(
        [FromQuery(Name = "session_key")] string? sessionKey,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayProbe(context))
        {
            return Forbidden();
        }

        if (string.IsNullOrWhiteSpace(sessionKey))
        {
            return KernelProblems.BadRequest("Missing session_key", "Query parameter 'session_key' is required.");
        }

        IKernelAuthorityControlPlane? controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is null)
        {
            return Unavailable();
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        DateTimeOffset? lastActivity = await controlPlane
            .GetSessionActivityAsync(tenant, sessionKey, cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(new KernelSessionActivityResponse(sessionKey.Trim(), lastActivity));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RecordSessionActivityAsync(
        KernelRecordSessionActivityRequest request,
        HttpContext context,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayProbe(context))
        {
            return Forbidden();
        }

        if (string.IsNullOrWhiteSpace(request.SessionKey))
        {
            return KernelProblems.BadRequest("Missing session_key", "Field 'session_key' is required.");
        }

        IKernelAuthorityControlPlane? controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is null)
        {
            return Unavailable();
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        await controlPlane.RecordSessionActivityAsync(
            tenant,
            request.SessionKey,
            request.ActorId ?? "unknown",
            request.ActivityAt ?? clock.UtcNow,
            cancellationToken).ConfigureAwait(false);

        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ClearSessionActivityAsync(
        KernelClearSessionActivityRequest request,
        HttpContext context,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayProbe(context))
        {
            return Forbidden();
        }

        if (string.IsNullOrWhiteSpace(request.SessionKey))
        {
            return KernelProblems.BadRequest("Missing session_key", "Field 'session_key' is required.");
        }

        IKernelAuthorityControlPlane? controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is null)
        {
            return Unavailable();
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        await controlPlane.ClearSessionActivityAsync(
            tenant,
            request.SessionKey,
            request.ClearedAt ?? clock.UtcNow,
            cancellationToken).ConfigureAwait(false);

        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<KernelRevocationRecordResult>, ProblemHttpResult>> RecordRevocationAsync(
        KernelRecordRevocationRequest request,
        HttpContext context,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayProbe(context))
        {
            return Forbidden();
        }

        if (string.IsNullOrWhiteSpace(request.ActorId))
        {
            return KernelProblems.BadRequest("Missing actor_id", "Field 'actor_id' is required.");
        }

        IKernelAuthorityControlPlane? controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is null)
        {
            return Unavailable();
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        KernelRevocationRecordResult result = await controlPlane.RecordRevocationAsync(
            tenant,
            request.ActorId,
            request.SessionId,
            request.RevokedAt ?? clock.UtcNow,
            request.Reason ?? "REVOKED",
            request.RevokedBy ?? request.ActorId,
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(result);
    }

    private static async Task<Results<Ok<KernelRefreshFamilyIssueResult>, ProblemHttpResult>> IssueRefreshFamilyAsync(
        KernelIssueRefreshFamilyRequest request,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayProbe(context))
        {
            return Forbidden();
        }

        if (string.IsNullOrWhiteSpace(request.FamilyId)
            || string.IsNullOrWhiteSpace(request.ActorId)
            || string.IsNullOrWhiteSpace(request.InitialTokenHash))
        {
            return KernelProblems.BadRequest("Invalid refresh family request", "Fields 'family_id', 'actor_id', and 'initial_token_hash' are required.");
        }

        IKernelAuthorityControlPlane? controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is null)
        {
            return Unavailable();
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        KernelRefreshFamilyIssueResult result = await controlPlane
            .IssueRefreshFamilyAsync(tenant, request, cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(result);
    }

    private static async Task<Results<Ok<KernelRefreshRotationResult>, ProblemHttpResult>> RotateRefreshTokenAsync(
        KernelRotateRefreshTokenRequest request,
        HttpContext context,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayProbe(context))
        {
            return Forbidden();
        }

        IKernelAuthorityControlPlane? controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is null)
        {
            return Unavailable();
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        KernelRefreshRotationResult result = await controlPlane.RotateRefreshTokenAsync(
            tenant,
            request.PresentedTokenHash,
            request.ReplacementTokenHash,
            request.Now ?? clock.UtcNow,
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(result);
    }

    private static async Task<Results<Ok<KernelRefreshRevokeResult>, ProblemHttpResult>> RevokeRefreshFamilyAsync(
        KernelRevokeRefreshFamilyRequest request,
        HttpContext context,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayProbe(context))
        {
            return Forbidden();
        }

        if (string.IsNullOrWhiteSpace(request.FamilyId))
        {
            return KernelProblems.BadRequest("Missing family_id", "Field 'family_id' is required.");
        }

        IKernelAuthorityControlPlane? controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is null)
        {
            return Unavailable();
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        KernelRefreshRevokeResult result = await controlPlane.RevokeRefreshFamilyAsync(
            tenant,
            request.FamilyId,
            request.ExpectedActorId,
            request.RevokedAt ?? clock.UtcNow,
            request.Reason ?? "USER_REVOKED",
            request.RevokedBy ?? request.ExpectedActorId ?? "unknown",
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(result);
    }

    private static async Task<Results<Ok<KernelRefreshRevokeResult>, ProblemHttpResult>> RevokeActorAsync(
        KernelRevokeActorRequest request,
        HttpContext context,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayProbe(context))
        {
            return Forbidden();
        }

        if (string.IsNullOrWhiteSpace(request.ActorId))
        {
            return KernelProblems.BadRequest("Missing actor_id", "Field 'actor_id' is required.");
        }

        IKernelAuthorityControlPlane? controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is null)
        {
            return Unavailable();
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        KernelRefreshRevokeResult result = await controlPlane.RevokeActorAsync(
            tenant,
            request.ActorId,
            request.SessionId,
            request.RevokedAt ?? clock.UtcNow,
            request.Reason ?? "USER_LOGOUT",
            request.RevokedBy ?? request.ActorId,
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(result);
    }

    private static async Task<Results<Ok<KernelRefreshFamilyStatusResponse>, ProblemHttpResult>> GetRefreshFamilyStatusAsync(
        string familyId,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!IsVerifiedGatewayProbe(context))
        {
            return Forbidden();
        }

        IKernelAuthorityControlPlane? controlPlane = context.RequestServices.GetService<IKernelAuthorityControlPlane>();
        if (controlPlane is null)
        {
            return Unavailable();
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        bool isRevoked = await controlPlane
            .IsRefreshFamilyRevokedAsync(tenant, familyId, cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(new KernelRefreshFamilyStatusResponse(familyId.Trim(), isRevoked));
    }

    private static bool IsVerifiedGatewayProbe(HttpContext context)
    {
        if (context.Items[GatewayAuthenticationHandler.PrincipalItemKey] is not Principal principal)
        {
            return false;
        }

        return string.Equals(principal.UserId, TrustOperators.GatewayAuthorityProbe.Id, StringComparison.Ordinal)
            && principal.Roles.Any(static r => string.Equals(r, "service", StringComparison.OrdinalIgnoreCase));
    }

    private static ProblemHttpResult Forbidden() =>
        KernelProblems.NotVisible("Internal authority control-plane endpoints are restricted to svc:gateway-authority.");

    private static ProblemHttpResult Unavailable() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Authority control plane unavailable",
            detail: "Kernel durable authority control plane is not available.");
}

/// <summary>Session activity watermark response.</summary>
public sealed record KernelSessionActivityResponse(
    [property: JsonPropertyName("session_key")] string SessionKey,
    [property: JsonPropertyName("last_activity_at")] DateTimeOffset? LastActivityAt);

/// <summary>Request payload to record a privileged session activity watermark.</summary>
public sealed record KernelRecordSessionActivityRequest(
    [property: JsonPropertyName("session_key")] string SessionKey,
    [property: JsonPropertyName("actor_id")] string? ActorId,
    [property: JsonPropertyName("activity_at")] DateTimeOffset? ActivityAt);

/// <summary>Request payload to clear a privileged session activity watermark.</summary>
public sealed record KernelClearSessionActivityRequest(
    [property: JsonPropertyName("session_key")] string SessionKey,
    [property: JsonPropertyName("cleared_at")] DateTimeOffset? ClearedAt);

/// <summary>Request payload to record a durable actor or session revocation.</summary>
public sealed record KernelRecordRevocationRequest(
    [property: JsonPropertyName("actor_id")] string ActorId,
    [property: JsonPropertyName("session_id")] string? SessionId,
    [property: JsonPropertyName("revoked_at")] DateTimeOffset? RevokedAt,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("revoked_by")] string? RevokedBy);

/// <summary>Request payload for atomic refresh-token rotation.</summary>
public sealed record KernelRotateRefreshTokenRequest(
    [property: JsonPropertyName("presented_token_hash")] string PresentedTokenHash,
    [property: JsonPropertyName("replacement_token_hash")] string ReplacementTokenHash,
    [property: JsonPropertyName("now")] DateTimeOffset? Now);

/// <summary>Request payload to revoke a single refresh-token family.</summary>
public sealed record KernelRevokeRefreshFamilyRequest(
    [property: JsonPropertyName("family_id")] string FamilyId,
    [property: JsonPropertyName("expected_actor_id")] string? ExpectedActorId,
    [property: JsonPropertyName("revoked_at")] DateTimeOffset? RevokedAt,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("revoked_by")] string? RevokedBy);

/// <summary>Request payload to revoke all refresh families and sessions for an actor.</summary>
public sealed record KernelRevokeActorRequest(
    [property: JsonPropertyName("actor_id")] string ActorId,
    [property: JsonPropertyName("session_id")] string? SessionId,
    [property: JsonPropertyName("revoked_at")] DateTimeOffset? RevokedAt,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("revoked_by")] string? RevokedBy);

/// <summary>Refresh family revocation status response.</summary>
public sealed record KernelRefreshFamilyStatusResponse(
    [property: JsonPropertyName("family_id")] string FamilyId,
    [property: JsonPropertyName("is_revoked")] bool IsRevoked);
