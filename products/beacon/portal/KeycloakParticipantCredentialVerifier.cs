using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Configuration for Keycloak back-channel participant step-up credential verification on <c>Cadence.Beacon.Portal</c>.
/// Uses a dedicated redirect-free client (<c>cadence-participant-esignature</c>) isolated from the browser PKCE client.
/// </summary>
public sealed class ParticipantSignatureCredentialOptions
{
    /// <summary>Default dedicated Keycloak client identifier for participant e-signature step-up.</summary>
    public const string DefaultClientId = "cadence-participant-esignature";

    /// <summary>Environment variable override for the Keycloak token endpoint.</summary>
    public const string TokenEndpointEnvironmentVariable = "OIDC_TOKEN_ENDPOINT";

    /// <summary>Hierarchical configuration key override for the Keycloak token endpoint.</summary>
    public const string TokenEndpointConfigurationKey = "BeaconPortal:OidcTokenEndpoint";

    /// <summary>Environment variable for the Keycloak realm authority.</summary>
    public const string AuthorityEnvironmentVariable = "OIDC_AUTHORITY";

    /// <summary>Hierarchical configuration key for the Keycloak realm authority.</summary>
    public const string AuthorityConfigurationKey = "BeaconPortal:OidcAuthority";

    /// <summary>Environment variable for the dedicated participant e-signature client ID.</summary>
    public const string ClientIdEnvironmentVariable = "OIDC_PARTICIPANT_SIGNATURE_CLIENT_ID";

    /// <summary>Hierarchical configuration key for the dedicated participant e-signature client ID.</summary>
    public const string ClientIdConfigurationKey = "BeaconPortal:ParticipantSignatureClientId";

    /// <summary>Environment variable for the confidential participant e-signature client secret (required outside Development/Test).</summary>
    public const string ClientSecretEnvironmentVariable = "OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET"; // pragma: allowlist secret

    /// <summary>Hierarchical configuration key for the confidential participant e-signature client secret (required outside Development/Test).</summary>
    public const string ClientSecretConfigurationKey = "BeaconPortal:ParticipantSignatureClientSecret"; // pragma: allowlist secret

    private const string DiscoveryDocumentSuffix = "/.well-known/openid-configuration";

    /// <summary>Absolute HTTP(S) Keycloak token endpoint derived from authority or explicitly configured.</summary>
    public Uri? TokenEndpoint { get; set; }

    /// <summary>Dedicated Keycloak direct-access-grant client identifier for participant step-up signing.</summary>
    public string ClientId { get; set; } = DefaultClientId;

    /// <summary>Confidential client secret (required outside Development/Test; optional only for the local Development public realm client).</summary>
    public string? ClientSecret { get; set; }

    /// <summary>
    /// Resolves the absolute HTTP(S) Keycloak token endpoint without throwing on malformed input
    /// so startup options validation fails closed cleanly.
    /// </summary>
    public static bool TryResolveTokenEndpoint(string? explicitTokenEndpoint, string? authority, out Uri? resolved)
    {
        if (!string.IsNullOrWhiteSpace(explicitTokenEndpoint))
        {
            return TryParseHttpUri(explicitTokenEndpoint, out resolved);
        }

        if (string.IsNullOrWhiteSpace(authority))
        {
            resolved = null;
            return false;
        }

        string realmBase = authority.Trim();
        if (realmBase.EndsWith(DiscoveryDocumentSuffix, StringComparison.Ordinal))
        {
            realmBase = realmBase[..^DiscoveryDocumentSuffix.Length];
        }

        return TryParseHttpUri($"{realmBase.TrimEnd('/')}/protocol/openid-connect/token", out resolved);
    }

    /// <summary>True when <paramref name="uri"/> is an absolute <c>http</c> or <c>https</c> URI.</summary>
    public static bool IsValidHttpUri(Uri? uri) =>
        uri is { IsAbsoluteUri: true }
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>True when <paramref name="uri"/> is an absolute <c>https</c> URI.</summary>
    public static bool IsValidHttpsUri(Uri? uri) =>
        uri is { IsAbsoluteUri: true }
        && uri.Scheme == Uri.UriSchemeHttps;

    private static bool TryParseHttpUri(string candidate, out Uri? parsed)
    {
        if (Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out Uri? uri) && IsValidHttpUri(uri))
        {
            parsed = uri;
            return true;
        }

        parsed = null;
        return false;
    }
}

/// <summary>
/// Verifies participant step-up credentials against Keycloak's token endpoint using a dedicated redirect-free client,
/// cryptographically validates the returned back-channel JWT against OIDC JWKS/issuer and participant claims, and
/// immediately revokes the ephemeral Keycloak session. Uses no automatic retries so brute-force lockout counters remain accurate.
/// </summary>
public sealed class KeycloakParticipantCredentialVerifier(
    HttpClient httpClient,
    IOptions<ParticipantSignatureCredentialOptions> options,
    IOptions<BeaconPortalAuthOptions> authOptions,
    IClock clock,
    ILogger<KeycloakParticipantCredentialVerifier> logger,
    IHttpContextAccessor? httpContextAccessor = null,
    KeycloakBackChannelTokenValidator? tokenValidator = null) : IParticipantCredentialVerifier
{
    /// <summary>Default HTTP timeout for back-channel Keycloak step-up verification.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly KeycloakBackChannelTokenValidator _tokenValidator = tokenValidator ?? new(authOptions, clock);

    internal KeycloakBackChannelTokenValidator TokenValidator => _tokenValidator;

    public async Task<ParticipantCredentialCheckResult> VerifyAsync(
        EdgeTenantId tenantId,
        string participantSubject,
        string password,
        string? totp,
        CancellationToken cancellationToken)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(participantSubject) || string.IsNullOrEmpty(password))
        {
            return new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Invalid);
        }

        ParticipantSignatureCredentialOptions settings = options.Value;
        if (!ParticipantSignatureCredentialOptions.IsValidHttpUri(settings.TokenEndpoint)
            || string.IsNullOrWhiteSpace(settings.ClientId))
        {
            logger.LogError("Participant step-up verification is misconfigured; check OIDC_TOKEN_ENDPOINT/OIDC_AUTHORITY and OIDC_PARTICIPANT_SIGNATURE_CLIENT_ID.");
            return new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Unavailable);
        }

        ParticipantCallerIdentity? caller = ResolveCallerIdentity();
        string expectedSubject = !string.IsNullOrWhiteSpace(caller?.ParticipantSubject)
            ? caller.ParticipantSubject.Trim()
            : participantSubject.Trim();
        string loginUsername = ResolveLoginUsername(caller, expectedSubject);

        List<KeyValuePair<string, string>> payload = BuildClientParameters(settings);
        payload.Add(new("grant_type", "password"));
        payload.Add(new("scope", "openid"));
        payload.Add(new("username", loginUsername));
        payload.Add(new("password", password));
        if (!string.IsNullOrWhiteSpace(totp))
        {
            payload.Add(new("totp", totp.Trim()));
        }

        KeycloakTokenPayload? tokenPayload;
        try
        {
            using var formContent = new FormUrlEncodedContent(payload);
            using HttpResponseMessage response = await httpClient
                .PostAsync(settings.TokenEndpoint, formContent, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            {
                KeycloakErrorPayload? errorPayload = await TryReadJsonAsync<KeycloakErrorPayload>(response, cancellationToken)
                    .ConfigureAwait(false);
                if (string.Equals(errorPayload?.Error, "invalid_grant", StringComparison.Ordinal))
                {
                    logger.LogWarning("Participant step-up credential check rejected by identity provider.");
                    return new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Invalid);
                }

                logger.LogError(
                    "Identity provider rejected participant signature client ({Error}); verify OIDC_PARTICIPANT_SIGNATURE_CLIENT_ID.",
                    errorPayload?.Error ?? "unknown");
                return new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Unavailable);
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogError(
                    "Identity provider token endpoint returned {StatusCode} during participant step-up verification.",
                    (int)response.StatusCode);
                return new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Unavailable);
            }

            tokenPayload = await response.Content
                .ReadFromJsonAsync<KeycloakTokenPayload>(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            if (ex is TaskCanceledException && cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            logger.LogError(ex, "Identity provider unavailable during participant step-up verification.");
            return new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Unavailable);
        }

        BackChannelTokenValidationResult tokenCheck = await _tokenValidator
            .ValidateAsync(tokenPayload?.AccessToken, tenantId, expectedSubject, settings.ClientId, cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(tokenPayload?.RefreshToken))
        {
            await RevokeEphemeralSessionAsync(settings, settings.TokenEndpoint!, tokenPayload.RefreshToken, cancellationToken)
                .ConfigureAwait(false);
        }

        if (tokenCheck.Outcome == ParticipantCredentialCheckOutcome.Unavailable)
        {
            logger.LogError(
                "Participant step-up back-channel JWT validation could not complete ({Reason}).",
                tokenCheck.FailureReason ?? "unavailable");
            return new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Unavailable);
        }

        if (tokenCheck.Outcome != ParticipantCredentialCheckOutcome.Verified
            || string.IsNullOrWhiteSpace(tokenCheck.VerifiedSubject))
        {
            logger.LogWarning(
                "Participant step-up back-channel JWT failed validation ({Reason}).",
                tokenCheck.FailureReason ?? "invalid");
            return new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Invalid);
        }

        string verifiedSubject = tokenCheck.VerifiedSubject;
        string resolvedDisplayName = !string.IsNullOrWhiteSpace(caller?.DisplayName)
            ? caller.DisplayName.Trim()
            : verifiedSubject;

        return new ParticipantCredentialCheckResult(
            ParticipantCredentialCheckOutcome.Verified,
            verifiedSubject,
            resolvedDisplayName);
    }

    private ParticipantCallerIdentity? ResolveCallerIdentity()
    {
        HttpContext? context = httpContextAccessor?.HttpContext;
        if (context is not null
            && context.Items.TryGetValue(ParticipantPortalHttpContextKeys.CallerItemKey, out object? raw)
            && raw is ParticipantCallerIdentity caller)
        {
            return caller;
        }

        return null;
    }

    private static string ResolveLoginUsername(ParticipantCallerIdentity? caller, string fallbackSubject)
    {
        if (!string.IsNullOrWhiteSpace(caller?.PreferredUsername))
        {
            return caller.PreferredUsername.Trim();
        }

        if (!string.IsNullOrWhiteSpace(caller?.DisplayName))
        {
            return caller.DisplayName.Trim();
        }

        return fallbackSubject;
    }

    private async Task RevokeEphemeralSessionAsync(
        ParticipantSignatureCredentialOptions settings,
        Uri tokenEndpoint,
        string refreshToken,
        CancellationToken cancellationToken)
    {
        string path = tokenEndpoint.AbsolutePath;
        if (!path.EndsWith("/token", StringComparison.Ordinal))
        {
            return;
        }

        Uri logoutEndpoint = new UriBuilder(tokenEndpoint)
        {
            Path = path[..^"token".Length] + "logout",
        }.Uri;

        List<KeyValuePair<string, string>> logoutFields = BuildClientParameters(settings);
        logoutFields.Add(new("refresh_token", refreshToken));

        try
        {
            using var formContent = new FormUrlEncodedContent(logoutFields);
            using HttpResponseMessage response = await httpClient
                .PostAsync(logoutEndpoint, formContent, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Best-effort revocation of participant step-up session returned {StatusCode}; session will expire naturally.",
                    (int)response.StatusCode);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (ex is TaskCanceledException && cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            logger.LogWarning(ex, "Best-effort revocation of participant step-up session failed; session will expire naturally.");
        }
    }

    private static List<KeyValuePair<string, string>> BuildClientParameters(ParticipantSignatureCredentialOptions settings)
    {
        var fields = new List<KeyValuePair<string, string>>
        {
            new("client_id", settings.ClientId.Trim()),
        };
        if (!string.IsNullOrWhiteSpace(settings.ClientSecret))
        {
            fields.Add(new("client_secret", settings.ClientSecret.Trim()));
        }

        return fields;
    }

    private static async Task<T?> TryReadJsonAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return default;
        }
        catch (NotSupportedException)
        {
            return default;
        }
    }

    private sealed record KeycloakErrorPayload([property: JsonPropertyName("error")] string? Error);

    private sealed record KeycloakTokenPayload(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken);
}

/// <summary>
/// Registers <see cref="ParticipantSignatureCredentialOptions"/> and <see cref="IParticipantCredentialVerifier"/>
/// with fail-closed startup validation outside Development and Test.
/// </summary>
public static class ParticipantCredentialVerificationRegistration
{
    /// <summary>
    /// Configures Keycloak back-channel participant step-up credential verification and fails closed outside Development/Test.
    /// </summary>
    public static IServiceCollection AddParticipantCredentialVerification(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        bool isDevOrTest = environment.IsDevelopment() || environment.IsEnvironment("Test");

        services.AddOptions<ParticipantSignatureCredentialOptions>()
            .Configure<IServiceProvider>((options, sp) =>
            {
                IConfiguration cfg = sp.GetService<IConfiguration>() ?? configuration;
                string? explicitTokenEndpoint = cfg[ParticipantSignatureCredentialOptions.TokenEndpointEnvironmentVariable]
                    ?? cfg[ParticipantSignatureCredentialOptions.TokenEndpointConfigurationKey];
                string? authority = cfg[ParticipantSignatureCredentialOptions.AuthorityEnvironmentVariable]
                    ?? cfg[ParticipantSignatureCredentialOptions.AuthorityConfigurationKey];

                if (options.TokenEndpoint is null
                    && ParticipantSignatureCredentialOptions.TryResolveTokenEndpoint(explicitTokenEndpoint, authority, out Uri? resolved))
                {
                    options.TokenEndpoint = resolved;
                }

                string? clientId = cfg[ParticipantSignatureCredentialOptions.ClientIdEnvironmentVariable]
                    ?? cfg[ParticipantSignatureCredentialOptions.ClientIdConfigurationKey];
                if (!string.IsNullOrWhiteSpace(clientId))
                {
                    options.ClientId = clientId.Trim();
                }

                options.ClientSecret ??= cfg[ParticipantSignatureCredentialOptions.ClientSecretEnvironmentVariable]
                    ?? cfg[ParticipantSignatureCredentialOptions.ClientSecretConfigurationKey];
            })
            .Validate(
                options => isDevOrTest
                    ? options.TokenEndpoint is null || ParticipantSignatureCredentialOptions.IsValidHttpUri(options.TokenEndpoint)
                    : ParticipantSignatureCredentialOptions.IsValidHttpsUri(options.TokenEndpoint),
                "Cadence.Beacon.Portal requires OIDC_TOKEN_ENDPOINT or OIDC_AUTHORITY to resolve to an absolute https URI outside Development/Test for participant step-up credential verification.")
            .Validate(
                options => isDevOrTest || !string.IsNullOrWhiteSpace(options.ClientId),
                $"{ParticipantSignatureCredentialOptions.ClientIdEnvironmentVariable} must not be empty or whitespace outside Development/Test.")
            .Validate(
                options => isDevOrTest || !string.IsNullOrWhiteSpace(options.ClientSecret),
                $"{ParticipantSignatureCredentialOptions.ClientSecretEnvironmentVariable} must be configured outside Development/Test for the confidential participant e-signature Keycloak client.")
            .ValidateOnStart();

        services.TryAddSingleton<KeycloakBackChannelTokenValidator>();
        services.AddHttpClient<KeycloakParticipantCredentialVerifier>(static client =>
                client.Timeout = KeycloakParticipantCredentialVerifier.DefaultTimeout)
            .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler
            {
                AllowAutoRedirect = false,
            });

        if (!isDevOrTest)
        {
            services.TryAddTransient<IParticipantCredentialVerifier>(static sp =>
                sp.GetRequiredService<KeycloakParticipantCredentialVerifier>());
        }
        else
        {
            services.TryAddSingleton<InMemoryParticipantCredentialVerifier>();
            services.TryAddTransient<IParticipantCredentialVerifier>(static sp =>
            {
                ParticipantSignatureCredentialOptions credOptions =
                    sp.GetRequiredService<IOptions<ParticipantSignatureCredentialOptions>>().Value;
                return credOptions.TokenEndpoint is not null
                    ? sp.GetRequiredService<KeycloakParticipantCredentialVerifier>()
                    : sp.GetRequiredService<InMemoryParticipantCredentialVerifier>();
            });
        }

        return services;
    }
}
