using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Apps.Gateway;

public sealed record RefreshTokenRequest(
    [property: JsonPropertyName("refresh_token")] string? RefreshToken,
    [property: JsonPropertyName("idp_refresh_token")] string? IdpRefreshToken = null);

public sealed record RefreshTokenResponse(
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("family_id")] string FamilyId,
    [property: JsonPropertyName("generation")] int Generation,
    [property: JsonPropertyName("access_token_expires_at")] DateTimeOffset AccessTokenExpiresAt,
    [property: JsonPropertyName("refresh_token_expires_at")] DateTimeOffset RefreshTokenExpiresAt,
    [property: JsonPropertyName("access_token")] string? AccessToken = null,
    [property: JsonPropertyName("idp_refresh_token")] string? IdpRefreshToken = null,
    [property: JsonPropertyName("token_type")] string? TokenType = null);

public sealed record RevokeSessionRequest(
    [property: JsonPropertyName("family_id")] string? FamilyId,
    [property: JsonPropertyName("reason")] string? Reason);

public sealed record LogoutSessionRequest(
    [property: JsonPropertyName("family_id")] string? FamilyId = null,
    [property: JsonPropertyName("idp_refresh_token")] string? IdpRefreshToken = null,
    [property: JsonPropertyName("all_sessions")] bool AllSessions = false,
    [property: JsonPropertyName("reason")] string? Reason = null);

/// <summary>
/// Gateway endpoints for live OIDC-brokered refresh-token rotation (with Kernel-persisted reuse-triggered
/// family revocation), immediate session revocation, and cross-host privileged logout propagation
/// (PLAT-FEAT-701, CORE-FEAT-731, CORE-NFR-703).
/// </summary>
public static class RefreshTokenEndpoints
{
    public const string RefreshPath = "/api/v1/auth/refresh";
    public const string RevokePath = "/api/v1/auth/revoke";
    public const string LogoutPath = "/api/v1/auth/logout";

    public static IEndpointRouteBuilder MapRefreshTokenEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost(RefreshPath, RotateRefreshTokenAsync)
            .WithName("RotateRefreshToken")
            .WithSummary("Atomically rotates a Kernel-persisted refresh token and brokers fresh OIDC credentials.")
            .AllowAnonymous()
            .Produces<RefreshTokenResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ExcludeFromDescription();

        app.MapPost(RevokePath, RevokeSessionAsync)
            .WithName("RevokeSession")
            .WithSummary("Durably revokes the caller's own refresh family or active session across all hosts.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ExcludeFromDescription();

        app.MapPost(LogoutPath, LogoutSessionAsync)
            .WithName("LogoutSession")
            .WithSummary("Durably revokes the caller's privileged session across all hosts and triggers OIDC back-channel logout.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ExcludeFromDescription();

        return app;
    }

    public static async Task<IResult> RotateRefreshTokenAsync(
        RefreshTokenRequest? request,
        IRefreshTokenFamilyService refreshService,
        IOidcSessionBroker oidcBroker,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request?.RefreshToken))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Missing refresh token",
                detail: "A valid refresh_token is required.",
                extensions: new Dictionary<string, object?> { ["code"] = "INVALID_REFRESH_TOKEN" });
        }

        RefreshTokenRotationResult rotation = await refreshService
            .RotateAsync(request.RefreshToken, cancellationToken)
            .ConfigureAwait(false);
        if (!rotation.Succeeded || rotation.Pair is null)
        {
            return TypedResults.Problem(
                statusCode: rotation.StatusCode == 0 ? StatusCodes.Status401Unauthorized : rotation.StatusCode,
                title: "Refresh denied",
                detail: rotation.ErrorDetail ?? "Refresh credential could not be rotated.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = rotation.ErrorCode ?? "REFRESH_DENIED",
                });
        }

        string? accessToken = null;
        string? nextIdpRefreshToken = null;
        string? tokenType = null;

        if (!string.IsNullOrWhiteSpace(request.IdpRefreshToken))
        {
            OidcRefreshBrokerResult brokerResult = await oidcBroker
                .RefreshAsync(request.IdpRefreshToken, cancellationToken)
                .ConfigureAwait(false);
            if (!brokerResult.Succeeded)
            {
                return TypedResults.Problem(
                    statusCode: brokerResult.StatusCode,
                    title: "Identity provider refresh failed",
                    detail: brokerResult.ErrorDetail ?? "Identity provider rejected refresh.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = brokerResult.ErrorCode ?? "IDP_REFRESH_REJECTED",
                    });
            }

            accessToken = brokerResult.AccessToken;
            nextIdpRefreshToken = brokerResult.RefreshToken;
            tokenType = brokerResult.TokenType;
        }

        return TypedResults.Ok(new RefreshTokenResponse(
            RefreshToken: rotation.Pair.RefreshToken,
            FamilyId: rotation.Pair.FamilyId,
            Generation: rotation.Pair.Generation,
            AccessTokenExpiresAt: rotation.Pair.AccessTokenExpiresAt,
            RefreshTokenExpiresAt: rotation.Pair.RefreshTokenExpiresAt,
            AccessToken: accessToken,
            IdpRefreshToken: nextIdpRefreshToken,
            TokenType: tokenType));
    }

    public static async Task<IResult> RevokeSessionAsync(
        RevokeSessionRequest? request,
        HttpContext httpContext,
        IRefreshTokenFamilyService refreshService,
        CancellationToken cancellationToken)
    {
        string? tenantId = httpContext.User.FindFirst(CadenceClaimTypes.TenantId)?.Value;
        string? subject = httpContext.User.FindFirst(CadenceClaimTypes.Subject)?.Value;
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(subject))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Missing revocation target",
                detail: "An authenticated tenant-scoped token is required to revoke a session or refresh family.");
        }

        string reason = string.IsNullOrWhiteSpace(request?.Reason) ? "USER_REVOKED" : request.Reason.Trim();
        try
        {
            if (!string.IsNullOrWhiteSpace(request?.FamilyId))
            {
                bool revoked = await refreshService
                    .RevokeFamilyForCallerAsync(request.FamilyId, tenantId, subject, reason, cancellationToken)
                    .ConfigureAwait(false);
                if (!revoked)
                {
                    return TypedResults.Problem(
                        statusCode: StatusCodes.Status404NotFound,
                        title: "Refresh family not found",
                        detail: "The requested refresh family was not found for the authenticated caller.");
                }

                return TypedResults.NoContent();
            }

            await refreshService
                .RevokeActorAsync(tenantId, subject, reason, sessionId: null, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.NoContent();
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return TypedResults.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Revocation control plane unavailable",
                detail: "Durable session revocation could not be confirmed by the Clinical Kernel.",
                extensions: new Dictionary<string, object?> { ["code"] = "K.Authority.RevocationUnavailable" });
        }
    }

    public static async Task<IResult> LogoutSessionAsync(
        LogoutSessionRequest? request,
        HttpContext httpContext,
        IRefreshTokenFamilyService refreshService,
        IAuthorityFreshnessService freshnessService,
        IOidcSessionBroker oidcBroker,
        IClock clock,
        CancellationToken cancellationToken)
    {
        string? tenantId = httpContext.User.FindFirst(CadenceClaimTypes.TenantId)?.Value;
        string? subject = httpContext.User.FindFirst(CadenceClaimTypes.Subject)?.Value;
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(subject))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Missing logout target",
                detail: "An authenticated tenant-scoped token is required to log out.");
        }

        string? sessionId = request is { AllSessions: true }
            ? null
            : httpContext.User.FindFirst("sid")?.Value;
        string reason = string.IsNullOrWhiteSpace(request?.Reason) ? "USER_LOGOUT" : request.Reason.Trim();

        try
        {
            if (!string.IsNullOrWhiteSpace(request?.FamilyId))
            {
                await refreshService
                    .RevokeFamilyForCallerAsync(request.FamilyId, tenantId, subject, reason, cancellationToken)
                    .ConfigureAwait(false);
            }

            await refreshService
                .RevokeActorAsync(tenantId, subject, reason, sessionId, cancellationToken)
                .ConfigureAwait(false);

            await freshnessService
                .PersistRevocationAsync(tenantId, subject, sessionId, clock.UtcNow, reason, subject, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return TypedResults.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Logout control plane unavailable",
                detail: "Durable cross-host logout could not be confirmed by the Clinical Kernel.",
                extensions: new Dictionary<string, object?> { ["code"] = "K.Authority.LogoutUnavailable" });
        }

        if (!string.IsNullOrWhiteSpace(request?.IdpRefreshToken))
        {
            await oidcBroker.LogoutAsync(request.IdpRefreshToken, cancellationToken).ConfigureAwait(false);
        }

        return TypedResults.NoContent();
    }
}
