using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Apps.Gateway;

public sealed record RefreshTokenRequest(
    [property: JsonPropertyName("refresh_token")] string? RefreshToken);

public sealed record RefreshTokenResponse(
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("family_id")] string FamilyId,
    [property: JsonPropertyName("generation")] int Generation,
    [property: JsonPropertyName("access_token_expires_at")] System.DateTimeOffset AccessTokenExpiresAt,
    [property: JsonPropertyName("refresh_token_expires_at")] System.DateTimeOffset RefreshTokenExpiresAt);

public sealed record RevokeSessionRequest(
    [property: JsonPropertyName("family_id")] string? FamilyId,
    [property: JsonPropertyName("reason")] string? Reason);

/// <summary>
/// Gateway endpoints for refresh-token rotation (with reuse-triggered refresh-family revocation) and immediate
/// session revocation (PLAT-FEAT-701, CORE-FEAT-731).
/// </summary>
public static class RefreshTokenEndpoints
{
    public const string RefreshPath = "/api/v1/auth/refresh";
    public const string RevokePath = "/api/v1/auth/revoke";

    public static IEndpointRouteBuilder MapRefreshTokenEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost(RefreshPath, RotateRefreshTokenAsync)
            .WithName("RotateRefreshToken")
            .WithSummary("Rotates a refresh token, enforcing privileged session ceilings, 1-second grant freshness, and reuse-triggered family revocation.")
            .AllowAnonymous()
            .Produces<RefreshTokenResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        app.MapPost(RevokePath, RevokeSessionAsync)
            .WithName("RevokeSession")
            .WithSummary("Immediately revokes the caller's refresh family and active session.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        return app;
    }

    internal static async Task<IResult> RotateRefreshTokenAsync(
        RefreshTokenRequest? request,
        IRefreshTokenFamilyService refreshService,
        CancellationToken cancellationToken)
    {
        var result = await refreshService
            .RotateAsync(request?.RefreshToken ?? string.Empty, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded || result.Pair is null)
        {
            return TypedResults.Problem(
                statusCode: result.StatusCode,
                title: "Refresh denied",
                detail: result.ErrorDetail ?? "Refresh credential could not be rotated.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = result.ErrorCode ?? "REFRESH_DENIED",
                });
        }

        return TypedResults.Ok(new RefreshTokenResponse(
            result.Pair.RefreshToken,
            result.Pair.FamilyId,
            result.Pair.Generation,
            result.Pair.AccessTokenExpiresAt,
            result.Pair.RefreshTokenExpiresAt));
    }

    internal static IResult RevokeSessionAsync(
        RevokeSessionRequest? request,
        HttpContext httpContext,
        IRefreshTokenFamilyService refreshService)
    {
        string reason = string.IsNullOrWhiteSpace(request?.Reason) ? "USER_REVOKED" : request.Reason.Trim();
        if (!string.IsNullOrWhiteSpace(request?.FamilyId))
        {
            refreshService.RevokeFamily(request.FamilyId, reason);
            return TypedResults.NoContent();
        }

        string? tenantId = httpContext.User.FindFirst(CadenceClaimTypes.TenantId)?.Value;
        string? subject = httpContext.User.FindFirst(CadenceClaimTypes.Subject)?.Value;
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(subject))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Missing revocation target",
                detail: "Provide a family_id or an authenticated tenant-scoped token.");
        }

        refreshService.RevokeActor(tenantId, subject, reason);
        return TypedResults.NoContent();
    }
}
