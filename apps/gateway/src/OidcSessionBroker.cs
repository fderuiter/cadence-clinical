using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Gateway.Signatures;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Gateway;

/// <summary>
/// Configuration for live Gateway OIDC refresh and back-channel logout propagation against Keycloak (CORE-NFR-703).
/// </summary>
public sealed class OidcSessionBrokerOptions
{
    public const string DefaultClientId = "cadence-web";

    /// <summary>Realm OIDC token endpoint (<c>.../protocol/openid-connect/token</c>).</summary>
    public Uri? TokenEndpoint { get; set; }

    /// <summary>Realm OIDC logout endpoint (<c>.../protocol/openid-connect/logout</c>).</summary>
    public Uri? LogoutEndpoint { get; set; }

    /// <summary>Realm OIDC token revocation endpoint (<c>.../protocol/openid-connect/revoke</c>).</summary>
    public Uri? RevocationEndpoint { get; set; }

    /// <summary>OIDC client identifier used for web session refresh and back-channel logout.</summary>
    public string ClientId { get; set; } = DefaultClientId;

    /// <summary>Optional client secret when the web/session OIDC client is confidential.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>Derives sibling OIDC endpoint URIs (<c>logout</c>, <c>revoke</c>) from <paramref name="tokenEndpoint"/>.</summary>
    public static Uri? DeriveSiblingEndpoint(Uri? tokenEndpoint, string endpointName)
    {
        if (tokenEndpoint is null)
        {
            return null;
        }

        string path = tokenEndpoint.AbsolutePath;
        if (!path.EndsWith("/token", StringComparison.Ordinal))
        {
            return null;
        }

        return new UriBuilder(tokenEndpoint) { Path = path[..^"token".Length] + endpointName }.Uri;
    }
}

/// <summary>Outcome of exchanging an IdP refresh token at the OIDC token endpoint.</summary>
public sealed record OidcRefreshBrokerResult(
    bool Succeeded,
    int StatusCode,
    string? AccessToken = null,
    string? RefreshToken = null,
    string? TokenType = null,
    int? ExpiresInSeconds = null,
    string? ErrorCode = null,
    string? ErrorDetail = null);

/// <summary>Outcome of propagating back-channel logout/revocation to the OIDC provider.</summary>
public sealed record OidcLogoutBrokerResult(bool Succeeded, int StatusCode, string? ErrorDetail = null);

/// <summary>
/// Back-channel OIDC broker for live refresh token exchange and IdP session logout/revocation (CORE-NFR-703).
/// Implementations must never log raw access or refresh tokens.
/// </summary>
public interface IOidcSessionBroker
{
    Task<OidcRefreshBrokerResult> RefreshAsync(string idpRefreshToken, CancellationToken cancellationToken = default);

    Task<OidcLogoutBrokerResult> LogoutAsync(string? idpRefreshToken, CancellationToken cancellationToken = default);
}

/// <summary>
/// Keycloak-backed <see cref="IOidcSessionBroker"/> reusing the back-channel HTTP pattern established by
/// <see cref="KeycloakCredentialVerifier"/>.
/// </summary>
public sealed class KeycloakOidcSessionBroker(
    HttpClient httpClient,
    IOptions<OidcSessionBrokerOptions> options,
    ILogger<KeycloakOidcSessionBroker>? logger = null) : IOidcSessionBroker
{
    private readonly ILogger<KeycloakOidcSessionBroker> _logger = logger ?? NullLogger<KeycloakOidcSessionBroker>.Instance;

    public async Task<OidcRefreshBrokerResult> RefreshAsync(string idpRefreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idpRefreshToken))
        {
            return new OidcRefreshBrokerResult(false, 401, ErrorCode: "INVALID_IDP_REFRESH_TOKEN", ErrorDetail: "IdP refresh token is required.");
        }

        OidcSessionBrokerOptions settings = options.Value;
        if (settings.TokenEndpoint is null)
        {
            return new OidcRefreshBrokerResult(false, 503, ErrorCode: "OIDC_BROKER_UNAVAILABLE", ErrorDetail: "OIDC token endpoint is not configured.");
        }

        List<KeyValuePair<string, string>> form = BuildClientFields(settings);
        form.Add(new("grant_type", "refresh_token"));
        form.Add(new("refresh_token", idpRefreshToken.Trim()));

        try
        {
            using var content = new FormUrlEncodedContent(form);
            using HttpResponseMessage response = await httpClient
                .PostAsync(settings.TokenEndpoint, content, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            {
                ErrorDto? error = await response.Content
                    .ReadFromJsonAsync<ErrorDto>(cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                _logger.LogWarning("OIDC refresh rejected by identity provider ({Error}).", error?.Error ?? "unknown");
                return new OidcRefreshBrokerResult(
                    Succeeded: false,
                    StatusCode: 401,
                    ErrorCode: "IDP_REFRESH_REJECTED",
                    ErrorDetail: "Identity provider rejected the refresh credential; reauthentication is required.");
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("OIDC token endpoint returned {Status} during refresh.", (int)response.StatusCode);
                return new OidcRefreshBrokerResult(
                    Succeeded: false,
                    StatusCode: 503,
                    ErrorCode: "OIDC_BROKER_UNAVAILABLE",
                    ErrorDetail: "Identity provider token endpoint is currently unavailable.");
            }

            TokenDto? dto = await response.Content
                .ReadFromJsonAsync<TokenDto>(cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(dto?.AccessToken))
            {
                return new OidcRefreshBrokerResult(
                    Succeeded: false,
                    StatusCode: 503,
                    ErrorCode: "OIDC_BROKER_MALFORMED",
                    ErrorDetail: "Identity provider returned an incomplete token response.");
            }

            return new OidcRefreshBrokerResult(
                Succeeded: true,
                StatusCode: 200,
                AccessToken: dto.AccessToken,
                RefreshToken: dto.RefreshToken,
                TokenType: string.IsNullOrWhiteSpace(dto.TokenType) ? "Bearer" : dto.TokenType,
                ExpiresInSeconds: dto.ExpiresIn);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _logger.LogError(ex, "Identity provider unreachable during token refresh.");
            return new OidcRefreshBrokerResult(
                Succeeded: false,
                StatusCode: 503,
                ErrorCode: "OIDC_BROKER_UNAVAILABLE",
                ErrorDetail: "Identity provider is unreachable during token refresh.");
        }
    }

    public async Task<OidcLogoutBrokerResult> LogoutAsync(string? idpRefreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idpRefreshToken))
        {
            return new OidcLogoutBrokerResult(true, 204);
        }

        OidcSessionBrokerOptions settings = options.Value;
        Uri? logoutEndpoint = settings.LogoutEndpoint ?? OidcSessionBrokerOptions.DeriveSiblingEndpoint(settings.TokenEndpoint, "logout");
        if (logoutEndpoint is null)
        {
            return new OidcLogoutBrokerResult(false, 503, "OIDC logout endpoint is not configured.");
        }

        List<KeyValuePair<string, string>> form = BuildClientFields(settings);
        form.Add(new("refresh_token", idpRefreshToken.Trim()));

        try
        {
            using var content = new FormUrlEncodedContent(form);
            using HttpResponseMessage response = await httpClient
                .PostAsync(logoutEndpoint, content, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("OIDC back-channel logout returned {Status}.", (int)response.StatusCode);
                return new OidcLogoutBrokerResult(false, (int)response.StatusCode, "Identity provider logout did not succeed.");
            }

            return new OidcLogoutBrokerResult(true, (int)response.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Identity provider unreachable during back-channel logout.");
            return new OidcLogoutBrokerResult(false, 503, "Identity provider unreachable during logout.");
        }
    }

    private static List<KeyValuePair<string, string>> BuildClientFields(OidcSessionBrokerOptions settings)
    {
        var fields = new List<KeyValuePair<string, string>> { new("client_id", settings.ClientId) };
        if (!string.IsNullOrWhiteSpace(settings.ClientSecret))
        {
            fields.Add(new("client_secret", settings.ClientSecret));
        }

        return fields;
    }

    private sealed record ErrorDto([property: JsonPropertyName("error")] string? Error);

    private sealed record TokenDto(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("token_type")] string? TokenType,
        [property: JsonPropertyName("expires_in")] int? ExpiresIn);
}
