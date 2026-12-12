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
            .WithSummary("Not yet live: refresh-token rotation endpoint pending gateway OIDC login issuance and access-token minting.")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status501NotImplemented)
            .ExcludeFromDescription();

        app.MapPost(RevokePath, RevokeSessionAsync)
            .WithName("RevokeSession")
            .WithSummary("Immediately revokes the caller's own refresh family or active session.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ExcludeFromDescription();

        return app;
    }

    internal static Task<IResult> RotateRefreshTokenAsync(
        RefreshTokenRequest? request,
        IRefreshTokenFamilyService refreshService,
        CancellationToken cancellationToken)
    {
        _ = request;
        _ = refreshService;
        _ = cancellationToken;

        return Task.FromResult<IResult>(TypedResults.Problem(
            statusCode: StatusCodes.Status501NotImplemented,
            title: "Refresh endpoint not yet live",
            detail: "Gateway refresh-token issuance and access-token minting are not yet wired to the OIDC login flow.",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "REFRESH_ENDPOINT_NOT_LIVE",
            }));
    }

    internal static IResult RevokeSessionAsync(
        RevokeSessionRequest? request,
        HttpContext httpContext,
        IRefreshTokenFamilyService refreshService)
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
        if (!string.IsNullOrWhiteSpace(request?.FamilyId))
        {
            if (!refreshService.RevokeFamilyForCaller(request.FamilyId, tenantId, subject, reason))
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Refresh family not found",
                    detail: "The requested refresh family was not found for the authenticated caller.");
            }

            return TypedResults.NoContent();
        }

        refreshService.RevokeActor(tenantId, subject, reason);
        return TypedResults.NoContent();
    }
}
