using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Unambiguous assembly entry-point marker for <c>WebApplicationFactory&lt;BeaconPortalEntryPoint&gt;</c> in multi-host test suites.
/// </summary>
public sealed class BeaconPortalEntryPoint
{
    public const string HostName = "Cadence.Beacon.Portal";

    private BeaconPortalEntryPoint()
    {
    }
}

/// <summary>
/// Validated participant caller identity resolved exclusively on <c>Cadence.Beacon.Portal</c>.
/// </summary>
public sealed record ParticipantCallerIdentity(
    string ActorId,
    EdgeTenantId TenantId,
    IReadOnlySet<string> Roles,
    IReadOnlySet<string> AssignedStudies,
    string ParticipantSubject,
    string DisplayName,
    string? PreferredUsername = null,
    IReadOnlySet<string>? AssignedSites = null);

/// <summary>
/// Authentication options for <c>Cadence.Beacon.Portal</c> participant OIDC and signed edge tokens.
/// </summary>
public sealed class BeaconPortalAuthOptions
{
    /// <summary>Default expected OIDC audience for participant tokens.</summary>
    public const string DefaultOidcAudience = "cadence-beacon-portal";

    /// <summary>Staff OIDC client identifier explicitly rejected at the participant edge.</summary>
    public const string ForbiddenStaffClientId = "cadence-web";

    /// <summary>Staff OIDC audience explicitly rejected at the participant edge.</summary>
    public const string ForbiddenStaffAudience = "cadence-api";

    /// <summary>Minimum length for an explicit HMAC participant token secret.</summary>
    public const int MinimumSecretLength = 32;

    /// <summary>OIDC issuer/authority URL (e.g. <c>http://localhost:8080/realms/cadence</c>).</summary>
    public string? OidcAuthority { get; set; }

    /// <summary>Expected OIDC audience (defaults to <c>cadence-beacon-portal</c>).</summary>
    public string OidcAudience { get; set; } = DefaultOidcAudience;

    /// <summary>Whether OIDC metadata retrieval requires HTTPS.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>Optional explicit issuer signing key for deterministic offline/integration OIDC tests.</summary>
    public SecurityKey? OidcSigningKey { get; set; }

    /// <summary>Optional explicit valid issuer override for deterministic offline/integration OIDC tests.</summary>
    public string? OidcValidIssuer { get; set; }

    /// <summary>Optional explicit HMAC signing secret for time-bounded <c>pt.*</c> tokens.</summary>
    public string? ParticipantTokenSecret { get; set; }
}

/// <summary>
/// Validates dedicated participant-edge bearer credentials independently of staff gateway authentication.
/// </summary>
public interface IParticipantTokenValidator
{
    /// <summary>
    /// Validates a participant token and returns a participant-scoped <see cref="ParticipantCallerIdentity"/>, or null if invalid or non-participant.
    /// </summary>
    ValueTask<ParticipantCallerIdentity?> ValidateAsync(string rawToken, CancellationToken cancellationToken = default);
}

/// <summary>
/// HMAC-SHA256 participant token issuer and validator dedicated to <c>Cadence.Beacon.Portal</c>
/// with mandatory <c>exp</c> validation against <see cref="IClock"/>.
/// </summary>
public sealed class HmacParticipantTokenValidator(
    string secret,
    IClock clock,
    TimeSpan? defaultLifetime = null) : IParticipantTokenValidator
{
    private static readonly TimeSpan DefaultTokenLifetime = TimeSpan.FromMinutes(15);

    private readonly byte[] _secretBytes = Encoding.UTF8.GetBytes(
        string.IsNullOrWhiteSpace(secret) || secret.Trim().Length < BeaconPortalAuthOptions.MinimumSecretLength
            ? throw new ArgumentException($"Participant token secret must be at least {BeaconPortalAuthOptions.MinimumSecretLength} characters.", nameof(secret))
            : secret.Trim());

    private readonly IClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly TimeSpan _defaultLifetime = defaultLifetime ?? DefaultTokenLifetime;

    private sealed record ParticipantTokenPayload(
        string typ,
        string sub,
        Guid tid,
        string[] studies,
        long exp,
        string? name = null,
        string[]? sites = null);

    public string IssueParticipantToken(
        EdgeTenantId tenantKey,
        EdgeParticipantId participantKey,
        params string[] assignedStudies) =>
        IssueParticipantToken(tenantKey, participantKey, displayName: null, expiresAtUtc: null, assignedStudies);

    public string IssueParticipantToken(
        EdgeTenantId tenantKey,
        EdgeParticipantId participantKey,
        string? displayName,
        params string[] assignedStudies) =>
        IssueParticipantToken(tenantKey, participantKey, displayName, expiresAtUtc: null, assignedStudies);

    public string IssueParticipantToken(
        EdgeTenantId tenantKey,
        EdgeParticipantId participantKey,
        string? displayName,
        DateTimeOffset? expiresAtUtc,
        params string[] assignedStudies) =>
        IssueParticipantToken(tenantKey, participantKey, displayName, expiresAtUtc, assignedSites: null, assignedStudies);

    public string IssueParticipantToken(
        EdgeTenantId tenantKey,
        EdgeParticipantId participantKey,
        string? displayName,
        DateTimeOffset? expiresAtUtc,
        IReadOnlyCollection<string>? assignedSites,
        params string[] assignedStudies)
    {
        DateTimeOffset expiry = expiresAtUtc ?? _clock.UtcNow.Add(_defaultLifetime);
        string[]? normalizedSites = assignedSites is { Count: > 0 }
            ? [.. assignedSites.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)]
            : null;
        string[] normalizedStudies = ParticipantStudyClaimNormalizer.Normalize(assignedStudies);
        var payload = new ParticipantTokenPayload(
            "participant",
            participantKey.ToString(),
            tenantKey.Value,
            normalizedStudies,
            expiry.ToUnixTimeSeconds(),
            string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim(),
            normalizedSites is { Length: > 0 } ? normalizedSites : null);
        string payloadJson = JsonSerializer.Serialize(payload);
        string encodedPayload = Convert.ToBase64String(Encoding.UTF8.GetBytes(payloadJson));
        string sig = ComputeSignature(encodedPayload);
        return $"pt.{encodedPayload}.{sig}";
    }

    public ValueTask<ParticipantCallerIdentity?> ValidateAsync(string rawToken, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Validate(rawToken));

    public ParticipantCallerIdentity? Validate(string rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        string[] parts = rawToken.Trim().Split('.', StringSplitOptions.None);
        if (parts.Length != 3 || !string.Equals(parts[0], "pt", StringComparison.Ordinal))
        {
            return null;
        }

        string expectedSig = ComputeSignature(parts[1]);
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedSig);
        byte[] actualBytes = Encoding.UTF8.GetBytes(parts[2]);
        if (expectedBytes.Length != actualBytes.Length
            || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            return null;
        }

        try
        {
            string json = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
            ParticipantTokenPayload? payload = JsonSerializer.Deserialize<ParticipantTokenPayload>(json);
            if (payload is null
                || !string.Equals(payload.typ, "participant", StringComparison.Ordinal)
                || payload.tid == Guid.Empty
                || payload.exp <= 0
                || payload.exp <= _clock.UtcNow.ToUnixTimeSeconds()
                || !Guid.TryParse(payload.sub, out Guid participantGuid)
                || participantGuid == Guid.Empty)
            {
                return null;
            }

            string subjectId = participantGuid.ToString("D");
            string verifiedDisplayName = string.IsNullOrWhiteSpace(payload.name) ? subjectId : payload.name.Trim();
            HashSet<string> assignedSites = payload.sites is { Length: > 0 }
                ? new HashSet<string>(payload.sites.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()), StringComparer.OrdinalIgnoreCase)
                : [with(StringComparer.OrdinalIgnoreCase)];
            return new ParticipantCallerIdentity(
                ActorId: subjectId,
                TenantId: new EdgeTenantId(payload.tid),
                Roles: new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
                AssignedStudies: new HashSet<string>(ParticipantStudyClaimNormalizer.Normalize(payload.studies), StringComparer.OrdinalIgnoreCase),
                ParticipantSubject: subjectId,
                DisplayName: verifiedDisplayName,
                AssignedSites: assignedSites);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string ComputeSignature(string encodedPayload)
    {
        byte[] mac = HMACSHA256.HashData(_secretBytes, Encoding.UTF8.GetBytes(encodedPayload));
        return Convert.ToHexStringLower(mac);
    }
}

/// <summary>
/// Validates participant OIDC JWT bearer tokens issued for <c>cadence-participant</c> using <see cref="IClock"/>,
/// rejecting staff <c>cadence-web</c> tokens and any non-participant roles.
/// </summary>
public sealed class OidcParticipantTokenValidator : IParticipantTokenValidator
{
    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(5);
    private static readonly HashSet<string> AllowedParticipantRoles =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "participant",
        "subject",
    ];

    private readonly IOptions<BeaconPortalAuthOptions> _options;
    private readonly IClock _clock;
    private readonly JwtSecurityTokenHandler _tokenHandler = new() { MapInboundClaims = false };
    private readonly ConfigurationManager<OpenIdConnectConfiguration>? _configManager;

    public OidcParticipantTokenValidator(IOptions<BeaconPortalAuthOptions> options, IClock clock)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

        string? authority = _options.Value.OidcAuthority;
        if (!string.IsNullOrWhiteSpace(authority) && _options.Value.OidcSigningKey is null)
        {
            string metadataAddress = authority.TrimEnd('/') + "/.well-known/openid-configuration";
            var retriever = new HttpDocumentRetriever { RequireHttps = _options.Value.RequireHttpsMetadata };
            _configManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                metadataAddress,
                new OpenIdConnectConfigurationRetriever(),
                retriever);
        }
    }

    public async ValueTask<ParticipantCallerIdentity?> ValidateAsync(string rawToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken)
            || rawToken.StartsWith("pt.", StringComparison.Ordinal))
        {
            return null;
        }

        BeaconPortalAuthOptions opts = _options.Value;
        string? validIssuer = !string.IsNullOrWhiteSpace(opts.OidcValidIssuer)
            ? opts.OidcValidIssuer.TrimEnd('/')
            : opts.OidcAuthority?.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(validIssuer))
        {
            return null;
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
                return null;
            }
        }
        else
        {
            return null;
        }

        string expectedAudience = string.IsNullOrWhiteSpace(opts.OidcAudience)
            ? BeaconPortalAuthOptions.DefaultOidcAudience
            : opts.OidcAudience.Trim();

        var validationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = validIssuer,
            ValidateAudience = true,
            ValidAudience = expectedAudience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = ClockSkew,
            LifetimeValidator = (notBefore, expires, _, _) => ValidateLifetime(notBefore, expires, _clock.UtcNow),
        };

        try
        {
            ClaimsPrincipal principal = _tokenHandler.ValidateToken(rawToken.Trim(), validationParameters, out SecurityToken validatedToken);
            if (validatedToken is not JwtSecurityToken jwt)
            {
                return null;
            }

            // Explicitly reject tokens issued for staff client cadence-web or staff audience cadence-api.
            string? azp = principal.FindFirst("azp")?.Value ?? principal.FindFirst("client_id")?.Value;
            if (string.Equals(azp, BeaconPortalAuthOptions.ForbiddenStaffClientId, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (jwt.Audiences.Any(a => string.Equals(a, BeaconPortalAuthOptions.ForbiddenStaffAudience, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            HashSet<string> roles = ExtractRoles(principal, jwt);
            if (roles.Count == 0 || !roles.All(AllowedParticipantRoles.Contains))
            {
                return null;
            }

            string? sub = principal.FindFirst("sub")?.Value;
            string? tid = principal.FindFirst("tenant_id")?.Value;
            if (!Guid.TryParse(sub, out Guid participantGuid) || participantGuid == Guid.Empty
                || !Guid.TryParse(tid, out Guid tenantGuid) || tenantGuid == Guid.Empty)
            {
                return null;
            }

            string[] studies = ParticipantStudyClaimNormalizer.Normalize(
                principal.FindAll("study_ids")
                    .Concat(principal.FindAll("study_id"))
                    .Select(static c => c.Value));

            HashSet<string> sites = principal.FindAll("site_ids")
                .Concat(principal.FindAll("site_id"))
                .Select(static c => c.Value)
                .Where(static v => !string.IsNullOrWhiteSpace(v))
                .Select(static v => v.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            string subjectId = participantGuid.ToString("D");
            string? rawPreferredUsername = principal.FindFirst("preferred_username")?.Value;
            string? preferredUsername = string.IsNullOrWhiteSpace(rawPreferredUsername)
                ? null
                : rawPreferredUsername.Trim();
            string displayName = preferredUsername
                ?? principal.FindFirst("name")?.Value
                ?? subjectId;

            return new ParticipantCallerIdentity(
                ActorId: subjectId,
                TenantId: new EdgeTenantId(tenantGuid),
                Roles: new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
                AssignedStudies: new HashSet<string>(studies, StringComparer.OrdinalIgnoreCase),
                ParticipantSubject: subjectId,
                DisplayName: displayName.Trim(),
                PreferredUsername: preferredUsername,
                AssignedSites: sites);
        }
        catch (SecurityTokenException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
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

/// <summary>
/// Dispatches participant bearer validation between OIDC JWT validation and explicit signed <c>pt.*</c> tokens.
/// </summary>
public sealed class CompositeParticipantTokenValidator(
    OidcParticipantTokenValidator oidcValidator,
    HmacParticipantTokenValidator? hmacValidator = null) : IParticipantTokenValidator
{
    public HmacParticipantTokenValidator? HmacValidator => hmacValidator;

    public ValueTask<ParticipantCallerIdentity?> ValidateAsync(string rawToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return ValueTask.FromResult<ParticipantCallerIdentity?>(null);
        }

        if (rawToken.Trim().StartsWith("pt.", StringComparison.Ordinal))
        {
            return hmacValidator is not null
                ? hmacValidator.ValidateAsync(rawToken, cancellationToken)
                : ValueTask.FromResult<ParticipantCallerIdentity?>(null);
        }

        return oidcValidator.ValidateAsync(rawToken, cancellationToken);
    }
}

/// <summary>
/// Normalizes participant study claims fail-closed by stripping blank and wildcard (<c>*</c>) entries.
/// </summary>
internal static class ParticipantStudyClaimNormalizer
{
    public static string[] Normalize(IEnumerable<string>? rawStudies)
    {
        if (rawStudies is null)
        {
            return [];
        }

        return [.. rawStudies
            .Where(static v => !string.IsNullOrWhiteSpace(v))
            .Select(static v => v.Trim())
            .Where(static v => !string.Equals(v, "*", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
