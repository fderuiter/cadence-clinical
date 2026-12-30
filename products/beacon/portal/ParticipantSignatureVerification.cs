using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Cadence.Beacon.Portal;

/// <summary>Outcome of a participant step-up credential verification attempt.</summary>
public enum ParticipantCredentialCheckOutcome
{
    Verified,
    Invalid,
    Unavailable,
}

/// <summary>Result of verifying a participant's step-up re-authentication credentials.</summary>
public sealed record ParticipantCredentialCheckResult(
    ParticipantCredentialCheckOutcome Outcome,
    string? Subject = null,
    string? DisplayName = null);

/// <summary>Dedicated participant-edge credential verifier for 21 CFR Part 11 step-up re-authentication.</summary>
public interface IParticipantCredentialVerifier
{
    /// <summary>Verifies the participant's step-up credential and optional TOTP code.</summary>
    Task<ParticipantCredentialCheckResult> VerifyAsync(
        EdgeTenantId tenantId,
        string participantSubject,
        string password,
        string? totp,
        CancellationToken cancellationToken);
}

/// <summary>
/// Thread-safe, fail-closed in-memory participant credential verifier using fixed-time SHA-256 comparison.
/// </summary>
public sealed class InMemoryParticipantCredentialVerifier : IParticipantCredentialVerifier
{
    private readonly ConcurrentDictionary<string, (byte[] PasswordHash, string DisplayName)> _credentials = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers or updates a verified participant credential for step-up re-authentication.</summary>
    public void RegisterCredential(
        EdgeTenantId tenantId,
        EdgeParticipantId participantKey,
        string password,
        string? displayName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        string subject = participantKey.ToString();
        string key = BuildKey(tenantId, subject);
        string resolvedName = string.IsNullOrWhiteSpace(displayName) ? subject : displayName.Trim();
        _credentials[key] = (SHA256.HashData(Encoding.UTF8.GetBytes(password)), resolvedName);
    }

    public Task<ParticipantCredentialCheckResult> VerifyAsync(
        EdgeTenantId tenantId,
        string participantSubject,
        string password,
        string? totp,
        CancellationToken cancellationToken)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(participantSubject) || string.IsNullOrEmpty(password))
        {
            return Task.FromResult(new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Invalid));
        }

        string key = BuildKey(tenantId, participantSubject.Trim());
        if (!_credentials.TryGetValue(key, out (byte[] PasswordHash, string DisplayName) entry))
        {
            return Task.FromResult(new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Invalid));
        }

        byte[] candidateHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        if (!CryptographicOperations.FixedTimeEquals(candidateHash, entry.PasswordHash))
        {
            return Task.FromResult(new ParticipantCredentialCheckResult(ParticipantCredentialCheckOutcome.Invalid));
        }

        return Task.FromResult(new ParticipantCredentialCheckResult(
            ParticipantCredentialCheckOutcome.Verified,
            participantSubject.Trim(),
            entry.DisplayName));
    }

    private static string BuildKey(EdgeTenantId tenantId, string subject) =>
        $"{tenantId.Value:D}|{subject}";
}

/// <summary>
/// Isolated participant-edge signing secret for v3 <c>X-Sig-Token</c> step-up tokens,
/// cryptographically distinct from staff <c>GATEWAY_SECRET</c> and <c>BEACON_EDGE_INTERNAL_KEY</c>.
/// </summary>
public sealed class ParticipantSignatureSigningOptions
{
    /// <summary>Environment/configuration key for the isolated participant step-up signing secret.</summary>
    public const string ConfigurationKey = "BEACON_PORTAL_SIGNATURE_SECRET"; // pragma: allowlist secret

    /// <summary>Hierarchical configuration key fallback.</summary>
    public const string HierarchicalKey = "BeaconPortal:SignatureSigningSecret";

    /// <summary>Minimum secret length in characters (256 bits of entropy floor).</summary>
    public const int MinimumSecretLength = 32;

    private string? _signingSecret;
    private byte[] _signingSecretBytes = [];

    /// <summary>Participant-edge HS256 signing secret.</summary>
    public string? SigningSecret
    {
        get => _signingSecret;
        set
        {
            _signingSecret = value;
            _signingSecretBytes = string.IsNullOrWhiteSpace(value) ? [] : Encoding.UTF8.GetBytes(value.Trim());
        }
    }

    /// <summary>Cached UTF-8 bytes of <see cref="SigningSecret"/>.</summary>
    public byte[] GetSecretBytes() => _signingSecretBytes;
}

/// <summary>Request body for participant 21 CFR Part 11 step-up signature re-authentication.</summary>
public sealed record ParticipantSignatureVerificationRequest(
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("password")] string? Password,
    [property: JsonPropertyName("totp")] string? Totp,
    [property: JsonPropertyName("action")] string? Action,
    [property: JsonPropertyName("semantic_action")] string? SemanticAction,
    [property: JsonPropertyName("batch_id")] string? BatchId);

/// <summary>Response body carrying the 60-second single-use v3 <c>X-Sig-Token</c>.</summary>
public sealed record ParticipantSignatureTokenResponse(
    [property: JsonPropertyName("sig_token")] string SigToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

/// <summary>Verified participant step-up signature token metadata.</summary>
public sealed record VerifiedParticipantSigToken(string TokenId, string VerifiedDisplayName);

/// <summary>
/// DB-free, <c>Cadence.Security</c>-free v3 <c>X-Sig-Token</c> verifier for <c>Cadence.Beacon.Portal</c>.
/// </summary>
public sealed class ParticipantSigTokenVerifier(
    IParticipantSigTokenUseStore useStore,
    IOptions<ParticipantSignatureSigningOptions> signingOptions,
    IClock clock)
{
    /// <summary>HTTP header carrying the single-use step-up signature token.</summary>
    public const string HeaderName = "X-Sig-Token";

    /// <summary>Canonical error code emitted on any step-up signature rejection.</summary>
    public const string ReauthenticationRequired = "REAUTHENTICATION_REQUIRED";

    /// <summary>Lifetime of issued participant step-up signature tokens.</summary>
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromSeconds(60);

    /// <summary>Allowed clock skew for step-up signature tokens.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(5);

    private readonly JwtSecurityTokenHandler _tokenHandler = new() { MapInboundClaims = false };

    public static string IssueToken(
        EdgeTenantId tenantId,
        string subject,
        string displayName,
        IReadOnlyList<string> roles,
        string action,
        string semanticAction,
        string? batchId,
        DateTimeOffset issuedAt,
        byte[] secretBytes)
    {
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must not be empty.", nameof(tenantId));
        }

        var claims = new Dictionary<string, object>
        {
            ["tenant_id"] = tenantId.Value.ToString("D"),
            ["username"] = displayName,
            ["roles"] = roles.ToArray(),
            ["action"] = action,
            ["semantic_action"] = semanticAction,
            ["sig_ver"] = "v3",
            [System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
        };
        if (!string.IsNullOrWhiteSpace(batchId))
        {
            claims["batch_id"] = batchId;
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity([new Claim(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub, subject)]),
            Claims = claims,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = issuedAt.Add(TokenLifetime).UtcDateTime,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(secretBytes), SecurityAlgorithms.HmacSha256),
        };

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }

    public async Task<VerifiedParticipantSigToken?> VerifyAndConsumeAsync(
        string? rawToken,
        EdgeTenantId expectedTenantId,
        string expectedSubject,
        string expectedAction,
        string expectedSemanticAction,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || expectedTenantId.IsEmpty)
        {
            return null;
        }

        byte[] secret = signingOptions.Value.GetSecretBytes();
        if (secret.Length < ParticipantSignatureSigningOptions.MinimumSecretLength)
        {
            return null;
        }

        DateTimeOffset now = clock.UtcNow;
        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(secret),
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = ClockSkew,
            LifetimeValidator = (notBefore, expires, _, _) => ValidateWindow(notBefore, expires, now),
        };

        JwtSecurityToken jwt;
        try
        {
            _tokenHandler.ValidateToken(rawToken.Trim(), parameters, out SecurityToken validated);
            if (validated is not JwtSecurityToken parsed
                || !string.Equals(parsed.Header.Alg, SecurityAlgorithms.HmacSha256, StringComparison.Ordinal))
            {
                return null;
            }

            jwt = parsed;
        }
        catch (SecurityTokenException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }

        DateTimeOffset issuedAt = new(DateTime.SpecifyKind(jwt.IssuedAt, DateTimeKind.Utc));
        DateTimeOffset validTo = new(DateTime.SpecifyKind(jwt.ValidTo, DateTimeKind.Utc));
        if (validTo - issuedAt > TokenLifetime + TimeSpan.FromSeconds(1)
            || issuedAt - ClockSkew > now
            || now >= validTo + ClockSkew)
        {
            return null;
        }

        string? jti = jwt.Id;
        string? sub = jwt.Claims.FirstOrDefault(static c => c.Type == "sub")?.Value;
        string? tokenTenantId = jwt.Claims.FirstOrDefault(static c => c.Type == "tenant_id")?.Value;
        string? sigVer = jwt.Claims.FirstOrDefault(static c => c.Type == "sig_ver")?.Value;
        string? action = jwt.Claims.FirstOrDefault(static c => c.Type == "action")?.Value;
        string? semanticAction = jwt.Claims.FirstOrDefault(static c => c.Type == "semantic_action")?.Value;
        string? username = jwt.Claims.FirstOrDefault(static c => c.Type == "username")?.Value;

        if (string.IsNullOrWhiteSpace(jti)
            || !Guid.TryParse(tokenTenantId, out Guid parsedTenantId)
            || parsedTenantId == Guid.Empty
            || parsedTenantId != expectedTenantId.Value
            || !string.Equals(sigVer, "v3", StringComparison.Ordinal)
            || !string.Equals(sub, expectedSubject, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(action, expectedAction, StringComparison.Ordinal)
            || !string.Equals(semanticAction, expectedSemanticAction, StringComparison.Ordinal))
        {
            return null;
        }

        DateTimeOffset retainUntil = validTo + ClockSkew;
        bool consumed = await useStore.TryRecordFirstUseAsync(jti, retainUntil, cancellationToken).ConfigureAwait(false);
        if (!consumed)
        {
            return null;
        }

        string verifiedName = string.IsNullOrWhiteSpace(username) ? expectedSubject : username.Trim();
        return new VerifiedParticipantSigToken(jti, verifiedName);
    }

    private static bool ValidateWindow(DateTime? notBefore, DateTime? expires, DateTimeOffset nowUtc)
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
}

/// <summary>
/// Registers and maps the rate-limited participant step-up signature verification endpoint on <c>Cadence.Beacon.Portal</c>.
/// </summary>
public static partial class ParticipantSignatureVerificationEndpoints
{
    /// <summary>Canonical participant step-up re-authentication endpoint path.</summary>
    public const string Path = "/api/v1/participant/auth/signature-verification";

    /// <summary>Rate-limiter policy name (5 attempts per minute per participant).</summary>
    public const string RateLimitPolicy = "participant-signature-verification";

    /// <summary>Maximum re-authentication attempts allowed per participant per minute.</summary>
    public const int AttemptsPerMinute = 5;

    private const int MaxActionLength = 512;

    /// <summary>
    /// Registers isolated participant-edge step-up signing options, credential verification, and verifier.
    /// </summary>
    public static IServiceCollection AddParticipantSignatureVerification(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddOptions<ParticipantSignatureSigningOptions>()
            .Configure<IServiceProvider>((options, sp) =>
            {
                IConfiguration cfg = sp.GetService<IConfiguration>() ?? configuration;
                options.SigningSecret ??= cfg[ParticipantSignatureSigningOptions.ConfigurationKey]
                    ?? cfg[ParticipantSignatureSigningOptions.HierarchicalKey];
            })
            .Validate(
                options => options.SigningSecret is { Length: >= ParticipantSignatureSigningOptions.MinimumSecretLength },
                $"{ParticipantSignatureSigningOptions.ConfigurationKey} must be set to a secret of at least {ParticipantSignatureSigningOptions.MinimumSecretLength} characters.")
            .Validate<IConfiguration>(
                (options, cfg) => IsIsolatedSecret(options.SigningSecret, cfg),
                $"{ParticipantSignatureSigningOptions.ConfigurationKey} must be cryptographically distinct from staff GATEWAY_SECRET, {BeaconInternalEdgeProtocol.InternalKeyEnvironmentVariable}, and BEACON_COMPREHENSION_TOKEN_KEY.")
            .ValidateOnStart();

        services.AddParticipantCredentialVerification(configuration, environment);
        services.TryAddSingleton<ParticipantSigTokenVerifier>();

        return services;
    }

    /// <summary>Maps <c>POST /api/v1/participant/auth/signature-verification</c>.</summary>
    public static IEndpointRouteBuilder MapParticipantSignatureVerificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(Path, IssueParticipantSignatureTokenAsync)
            .WithTags("Beacon Participant")
            .WithName("IssueParticipantSignatureToken")
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<ParticipantSignatureTokenResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return endpoints;
    }

    private static async Task<Results<Ok<ParticipantSignatureTokenResponse>, ValidationProblem, ProblemHttpResult>> IssueParticipantSignatureTokenAsync(
        ParticipantSignatureVerificationRequest request,
        HttpContext httpContext,
        IParticipantCredentialVerifier credentials,
        IOptions<ParticipantSignatureSigningOptions> signing,
        IClock clock,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        ILogger logger = loggerFactory.CreateLogger(typeof(ParticipantSignatureVerificationEndpoints));
        if (!httpContext.Items.TryGetValue(ParticipantPortalHttpContextKeys.CallerItemKey, out object? rawCaller)
            || rawCaller is not ParticipantCallerIdentity caller
            || caller.TenantId.IsEmpty
            || string.IsNullOrWhiteSpace(caller.ParticipantSubject))
        {
            return Problem(StatusCodes.Status403Forbidden, "SIGNER_IDENTITY_INCOMPLETE", "Participant identity claims are incomplete.");
        }

        Dictionary<string, string[]> errors = Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (!caller.Roles.Contains("participant"))
        {
            return Problem(StatusCodes.Status403Forbidden, "SIGNATURE_NOT_PERMITTED", "Only verified participants may obtain participant step-up tokens.");
        }

        if (!string.IsNullOrWhiteSpace(request.Username)
            && !string.Equals(request.Username.Trim(), caller.ParticipantSubject, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(request.Username.Trim(), caller.DisplayName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(request.Username.Trim(), caller.PreferredUsername, StringComparison.OrdinalIgnoreCase))
        {
            return Problem(StatusCodes.Status403Forbidden, "SIGNER_MISMATCH", "An electronic signature can only be applied by the signed-in participant.");
        }

        ParticipantCredentialCheckResult check = await credentials
            .VerifyAsync(caller.TenantId, caller.ParticipantSubject, request.Password!, request.Totp, cancellationToken)
            .ConfigureAwait(false);
        if (check.Outcome == ParticipantCredentialCheckOutcome.Unavailable)
        {
            return Problem(StatusCodes.Status503ServiceUnavailable, "IDENTITY_PROVIDER_UNAVAILABLE", "Credentials could not be verified right now. Try again.");
        }

        if (check.Outcome != ParticipantCredentialCheckOutcome.Verified
            || !string.Equals(check.Subject, caller.ParticipantSubject, StringComparison.Ordinal))
        {
            logger.LogWarning("Participant e-signature re-authentication failed for {Subject} ({SemanticAction}).", caller.ParticipantSubject, request.SemanticAction);
            return Problem(StatusCodes.Status401Unauthorized, "INVALID_CREDENTIALS", "The credentials entered are not valid for the signed-in participant.");
        }

        string fallbackName = !string.IsNullOrWhiteSpace(check.DisplayName) ? check.DisplayName.Trim() : caller.ParticipantSubject;
        string verifiedDisplayName = !string.IsNullOrWhiteSpace(caller.DisplayName)
            && !string.Equals(caller.DisplayName, caller.ParticipantSubject, StringComparison.OrdinalIgnoreCase)
            ? caller.DisplayName.Trim()
            : fallbackName;

        string token = ParticipantSigTokenVerifier.IssueToken(
            caller.TenantId,
            caller.ParticipantSubject,
            verifiedDisplayName,
            caller.Roles.ToArray(),
            request.Action!,
            request.SemanticAction!,
            NullIfBlank(request.BatchId),
            clock.UtcNow,
            signing.Value.GetSecretBytes());

        logger.LogInformation("Participant e-signature token issued to {Subject} for {SemanticAction} on {Action}.", caller.ParticipantSubject, request.SemanticAction, request.Action);
        httpContext.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(new ParticipantSignatureTokenResponse(token, (int)ParticipantSigTokenVerifier.TokenLifetime.TotalSeconds));
    }

    private static Dictionary<string, string[]> Validate(ParticipantSignatureVerificationRequest request)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(request.Password))
        {
            errors["password"] = ["Re-enter your credential to sign."];
        }

        if (request.Action is not { Length: > 0 and <= MaxActionLength } action
            || !action.StartsWith("/api/v1/participant/", StringComparison.Ordinal)
            || action.Any(char.IsWhiteSpace)
            || action.Contains("..", StringComparison.Ordinal))
        {
            errors["action"] = ["Name the participant API path being signed, for example /api/v1/participant/studies/{studyKey}/consent."];
        }

        if (request.SemanticAction is null || !SemanticActionPattern().IsMatch(request.SemanticAction))
        {
            errors["semantic_action"] = ["Name the signature's meaning as a namespaced action, for example beacon.consent.capture."];
        }

        return errors;
    }

    private static bool IsIsolatedSecret(string? secret, IConfiguration cfg)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        string trimmed = secret.Trim();
        string?[] forbidden =
        [
            cfg["GATEWAY_SECRET"],
            cfg["BEACON_COMPREHENSION_TOKEN_KEY"],
            cfg[BeaconInternalEdgeProtocol.InternalKeyEnvironmentVariable],
            cfg[BeaconInternalEdgeProtocol.InternalKeyConfigurationKey],
        ];

        foreach (string? other in forbidden)
        {
            if (!string.IsNullOrWhiteSpace(other)
                && string.Equals(trimmed, other.Trim(), StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static ProblemHttpResult Problem(int status, string code, string detail) =>
        TypedResults.Problem(statusCode: status, detail: detail, extensions: new Dictionary<string, object?> { ["error"] = code });

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z][a-z0-9_]*){1,4}$", RegexOptions.CultureInvariant)]
    private static partial Regex SemanticActionPattern();
}
