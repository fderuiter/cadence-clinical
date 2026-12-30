using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Kernel.Time;

using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Result of cryptographically validating a back-channel Keycloak step-up <c>access_token</c>.
/// </summary>
internal sealed record BackChannelTokenValidationResult(
    ParticipantCredentialCheckOutcome Outcome,
    string? VerifiedSubject = null,
    string? FailureReason = null);

/// <summary>
/// Cryptographically validates Keycloak back-channel step-up JWTs against <see cref="BeaconPortalAuthOptions"/>
/// JWKS/issuer configuration and <see cref="IClock"/>, enforcing client, audience, tenant, subject, and participant role claims.
/// Designed to be registered as a singleton so <see cref="ConfigurationManager{T}"/> caches OIDC metadata and JWKS across requests.
/// </summary>
public sealed class KeycloakBackChannelTokenValidator : IDisposable
{
    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(5);

    private readonly IOptions<BeaconPortalAuthOptions> _authOptions;
    private readonly IClock _clock;
    private readonly JwtSecurityTokenHandler _tokenHandler = new() { MapInboundClaims = false };
    private readonly HttpClient? _metadataHttpClient;
    private readonly ConfigurationManager<OpenIdConnectConfiguration>? _configManager;

    /// <summary>
    /// Initializes a new instance of <see cref="KeycloakBackChannelTokenValidator"/>.
    /// </summary>
    public KeycloakBackChannelTokenValidator(
        IOptions<BeaconPortalAuthOptions> authOptions,
        IClock clock)
    {
        _authOptions = authOptions ?? throw new ArgumentNullException(nameof(authOptions));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

        BeaconPortalAuthOptions opts = _authOptions.Value;
        if (!string.IsNullOrWhiteSpace(opts.OidcAuthority) && opts.OidcSigningKey is null)
        {
            string metadataAddress = opts.OidcAuthority.TrimEnd('/') + "/.well-known/openid-configuration";
            _metadataHttpClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = KeycloakParticipantCredentialVerifier.DefaultTimeout,
            };
            var retriever = new HttpDocumentRetriever(_metadataHttpClient)
            {
                RequireHttps = opts.RequireHttpsMetadata,
            };
            _configManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                metadataAddress,
                new OpenIdConnectConfigurationRetriever(),
                retriever);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _metadataHttpClient?.Dispose();

    internal async Task<BackChannelTokenValidationResult> ValidateAsync(
        string? rawAccessToken,
        EdgeTenantId expectedTenantId,
        string expectedSubject,
        string expectedClientId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawAccessToken))
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Invalid,
                FailureReason: "missing_access_token");
        }

        BeaconPortalAuthOptions opts = _authOptions.Value;
        string? validIssuer = !string.IsNullOrWhiteSpace(opts.OidcValidIssuer)
            ? opts.OidcValidIssuer.TrimEnd('/')
            : opts.OidcAuthority?.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(validIssuer))
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Unavailable,
                FailureReason: "oidc_issuer_not_configured");
        }

        ICollection<SecurityKey> signingKeys;
        if (opts.OidcSigningKey is not null)
        {
            signingKeys = [opts.OidcSigningKey];
        }
        else if (_configManager is not null)
        {
            try
            {
                OpenIdConnectConfiguration oidcConfig = await _configManager
                    .GetConfigurationAsync(cancellationToken)
                    .ConfigureAwait(false);
                signingKeys = oidcConfig.SigningKeys;
            }
            catch (Exception)
            {
                return new BackChannelTokenValidationResult(
                    ParticipantCredentialCheckOutcome.Unavailable,
                    FailureReason: "oidc_jwks_unavailable");
            }
        }
        else
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Unavailable,
                FailureReason: "oidc_signing_keys_not_configured");
        }

        var validationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = validIssuer,
            ValidateAudience = false,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = ClockSkew,
            LifetimeValidator = (notBefore, expires, _, _) => ValidateLifetime(notBefore, expires, _clock.UtcNow),
        };

        ClaimsPrincipal principal;
        JwtSecurityToken jwt;
        try
        {
            principal = _tokenHandler.ValidateToken(rawAccessToken.Trim(), validationParameters, out SecurityToken validatedToken);
            if (validatedToken is not JwtSecurityToken parsedJwt)
            {
                return new BackChannelTokenValidationResult(
                    ParticipantCredentialCheckOutcome.Invalid,
                    FailureReason: "invalid_token_type");
            }

            jwt = parsedJwt;
        }
        catch (SecurityTokenException)
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Invalid,
                FailureReason: "signature_or_lifetime_invalid");
        }
        catch (ArgumentException)
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Invalid,
                FailureReason: "malformed_jwt");
        }

        string? azp = principal.FindFirst("azp")?.Value ?? principal.FindFirst("client_id")?.Value;
        if (string.IsNullOrWhiteSpace(azp)
            || string.Equals(azp.Trim(), BeaconPortalAuthOptions.ForbiddenStaffClientId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(azp.Trim(), expectedClientId.Trim(), StringComparison.Ordinal))
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Invalid,
                FailureReason: "azp_mismatch");
        }

        if (jwt.Audiences.Any(static a =>
            string.Equals(a, BeaconPortalAuthOptions.ForbiddenStaffAudience, StringComparison.OrdinalIgnoreCase)))
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Invalid,
                FailureReason: "forbidden_staff_audience");
        }

        string? rawTenantId = principal.FindFirst("tenant_id")?.Value;
        if (!Guid.TryParse(rawTenantId, out Guid tokenTenantGuid)
            || tokenTenantGuid == Guid.Empty
            || tokenTenantGuid != expectedTenantId.Value)
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Invalid,
                FailureReason: "tenant_id_mismatch");
        }

        string? sub = principal.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(sub)
            || !string.Equals(sub.Trim(), expectedSubject, StringComparison.Ordinal))
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Invalid,
                FailureReason: "subject_mismatch");
        }

        HashSet<string> roles = ExtractRoles(principal, jwt);
        if (!roles.Contains("participant"))
        {
            return new BackChannelTokenValidationResult(
                ParticipantCredentialCheckOutcome.Invalid,
                FailureReason: "participant_role_missing");
        }

        return new BackChannelTokenValidationResult(
            ParticipantCredentialCheckOutcome.Verified,
            VerifiedSubject: sub.Trim());
    }

    private static bool ValidateLifetime(DateTime? notBefore, DateTime? expires, DateTimeOffset nowUtc)
    {
        if (!expires.HasValue)
        {
            return false;
        }

        DateTimeOffset exp = new(DateTime.SpecifyKind(expires.Value, DateTimeKind.Utc));
        if (exp + ClockSkew <= nowUtc)
        {
            return false;
        }

        if (notBefore.HasValue)
        {
            DateTimeOffset nbf = new(DateTime.SpecifyKind(notBefore.Value, DateTimeKind.Utc));
            if (nbf - ClockSkew > nowUtc)
            {
                return false;
            }
        }

        return true;
    }

    private static HashSet<string> ExtractRoles(ClaimsPrincipal principal, JwtSecurityToken jwt)
    {
        var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Claim claim in principal.Claims)
        {
            if (claim.Type is "role" or "roles" or ClaimTypes.Role && !string.IsNullOrWhiteSpace(claim.Value))
            {
                roles.Add(claim.Value.Trim());
            }
        }

        if (jwt.Payload.TryGetValue("realm_access", out object? realmAccess)
            && realmAccess is JsonElement realmElement
            && realmElement.TryGetProperty("roles", out JsonElement rolesArray)
            && rolesArray.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in rolesArray.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    roles.Add(item.GetString()!.Trim());
                }
            }
        }

        return roles;
    }
}
