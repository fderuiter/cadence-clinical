using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Gateway.Signatures;

/// <summary>
/// Body of a signature re-authentication request. <see cref="Username"/> is optional; when sent it must be the
/// caller's own. The password is only forwarded to the identity provider.
/// </summary>
public sealed record SignatureVerificationRequest(
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("password")] string? Password,
    [property: JsonPropertyName("totp")] string? Totp,
    [property: JsonPropertyName("action")] string? Action,
    [property: JsonPropertyName("semantic_action")] string? SemanticAction,
    [property: JsonPropertyName("batch_id")] string? BatchId);

public sealed record SignatureTokenResponse(
    [property: JsonPropertyName("sig_token")] string SigToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

/// <summary>
/// Production assurance policy for 21 CFR Part 11 step-up electronic signature verification.
/// Defaults to enforced outside Development/demo so every permitted signing role must provide a
/// 6-digit TOTP code and pass fresh step-up <c>acr</c>/<c>amr</c>/<c>auth_time</c> claim verification.
/// </summary>
public sealed class GatewaySignatureAssuranceOptions
{
    /// <summary>Maximum allowed age of the step-up <c>auth_time</c> claim relative to <see cref="IClock.UtcNow"/>.</summary>
    public static readonly TimeSpan DefaultMaxStepUpAuthAge = TimeSpan.FromMinutes(5);

    /// <summary>Maximum allowed positive clock skew for <c>auth_time</c>.</summary>
    public static readonly TimeSpan MaxAllowedFutureSkew = TimeSpan.FromMinutes(1);

    /// <summary>When true, all permitted Part 11 signing roles require 6-digit TOTP and verified step-up MFA claims.</summary>
    public bool RequireStepUpMfaForAllSigningRoles { get; set; } = true;

    /// <summary>Maximum age allowed for the step-up authentication timestamp.</summary>
    public TimeSpan MaxStepUpAuthAge { get; set; } = DefaultMaxStepUpAuthAge;
}

/// <summary>
/// The e-signature step-up endpoint: the signed-in caller re-enters their password (and 6-digit TOTP under
/// production assurance policy), the gateway checks credentials and step-up assurance with Keycloak, and returns
/// a single-use, 60-second <c>X-Sig-Token</c> bound to one action (21 CFR 11.200(a)(1)).
/// @req:PRD-SYS-053
/// </summary>
public static partial class SignatureTokenEndpoints
{
    public const string Path = "/api/v1/auth/signature-verification";
    public const string RateLimitPolicy = "signature-verification";

    /// <summary>Attempts one signer may make per minute before the gateway answers 429.</summary>
    public const int AttemptsPerMinute = 5;

    private const string UsernameClaim = "preferred_username";
    private const int MaxActionLength = 512;

    private static readonly HashSet<string> MfaAmrValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "mfa",
        "otp",
        "totp",
        "hwk",
        "swk",
        "fido",
        "webauthn",
    };

    private static readonly HashSet<string> MfaAcrValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "mfa",
        "aal2",
        "aal3",
        "loa2",
        "loa3",
        "urn:cadence:acr:mfa",
        "2",
        "3",
    };

    public static IEndpointRouteBuilder MapSignatureTokenEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost(Path, IssueSignatureTokenAsync)
            .WithName("IssueSignatureToken")
            .WithSummary("Re-authenticates the signer and issues a single-use e-signature token for one action.")
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<SignatureTokenResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return app;
    }

    public static async Task<Results<Ok<SignatureTokenResponse>, ValidationProblem, ProblemHttpResult>> IssueSignatureTokenAsync(
        SignatureVerificationRequest request,
        HttpContext httpContext,
        ICredentialVerifier credentials,
        IOptions<GatewaySigningOptions> signing,
        IOptions<GatewaySignatureAssuranceOptions> assuranceOptions,
        IClock clock,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(SignatureTokenEndpoints));
        var assurance = assuranceOptions.Value;
        var user = httpContext.User;
        string? subject = user.FindFirst(CadenceClaimTypes.Subject)?.Value;
        string? username = user.FindFirst(UsernameClaim)?.Value;
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(username))
        {
            return Problem(StatusCodes.Status403Forbidden, "SIGNER_IDENTITY_INCOMPLETE", "The sign-in token carries no subject or username to re-authenticate.");
        }

        var errors = Validate(request, assurance.RequireStepUpMfaForAllSigningRoles);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (!string.IsNullOrWhiteSpace(request.Username) && !string.Equals(request.Username.Trim(), username, StringComparison.OrdinalIgnoreCase))
        {
            return Problem(StatusCodes.Status403Forbidden, "SIGNER_MISMATCH", "An electronic signature can only be applied by the signed-in user.");
        }

        var roles = user.FindAll(GatewayIdentityForwarding.RoleClaimType).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList();
        if (!SigTokenIssuer.MayObtainSignatureToken(roles))
        {
            return Problem(StatusCodes.Status403Forbidden, "SIGNATURE_NOT_PERMITTED", "Auditors and inspectors cannot apply electronic signatures.");
        }

        string? normalizedTotp = NullIfBlank(request.Totp);
        var check = await credentials.VerifyAsync(username, request.Password!, normalizedTotp, cancellationToken).ConfigureAwait(false);
        if (check.Outcome == CredentialCheckOutcome.Unavailable)
        {
            return Problem(StatusCodes.Status503ServiceUnavailable, "IDENTITY_PROVIDER_UNAVAILABLE", "Credentials could not be checked right now. Try again.");
        }

        if (check.Outcome != CredentialCheckOutcome.Verified || !string.Equals(check.Subject, subject, StringComparison.Ordinal))
        {
            logger.LogWarning("E-signature re-authentication failed for {Subject} ({SemanticAction}).", subject, request.SemanticAction);
            return Problem(StatusCodes.Status401Unauthorized, "INVALID_CREDENTIALS", "The credentials entered are not valid for the signed-in user.");
        }

        var now = clock.UtcNow;
        if (assurance.RequireStepUpMfaForAllSigningRoles)
        {
            if (!HasVerifiedStepUpMfa(check))
            {
                logger.LogWarning("E-signature step-up MFA assurance missing for {Subject} ({SemanticAction}).", subject, request.SemanticAction);
                return Problem(
                    StatusCodes.Status403Forbidden,
                    "SIGNATURE_MFA_REQUIRED",
                    "Production assurance policy requires a verified 6-digit TOTP step-up MFA claim (acr/amr) for all Part 11 signing roles.");
            }

            if (!IsStepUpAuthFresh(check.AuthenticatedAt, now, assurance.MaxStepUpAuthAge))
            {
                logger.LogWarning("E-signature step-up auth_time stale or missing for {Subject} ({SemanticAction}).", subject, request.SemanticAction);
                return Problem(
                    StatusCodes.Status401Unauthorized,
                    "SIGNATURE_STEPUP_STALE",
                    "Step-up authentication freshness could not be verified. Re-enter your password and current 6-digit authenticator code.");
            }
        }

        string token = SigTokenIssuer.Issue(
            new SigTokenGrant(subject, username, roles, request.Action!, request.SemanticAction!, NullIfBlank(request.BatchId)),
            now,
            signing.Value.GetSecretBytes());
        logger.LogInformation("E-signature token issued to {Subject} for {SemanticAction} on {Action}.", subject, request.SemanticAction, request.Action);

        httpContext.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(new SignatureTokenResponse(token, (int)SigTokenClaims.Lifetime.TotalSeconds));
    }

    private static Dictionary<string, string[]> Validate(SignatureVerificationRequest request, bool requireStepUpMfa)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(request.Password))
        {
            errors["password"] = ["Re-enter your password to sign."];
        }

        string? trimmedTotp = NullIfBlank(request.Totp);
        if (requireStepUpMfa && (trimmedTotp is null || !TotpCodePattern().IsMatch(trimmedTotp)))
        {
            errors["totp"] = ["Enter a valid 6-digit authenticator code (TOTP) to apply this Part 11 signature."];
        }

        if (request.Action is not { Length: > 0 and <= MaxActionLength } action
            || !action.StartsWith("/api/v1/", StringComparison.Ordinal)
            || action.Any(char.IsWhiteSpace)
            || action.Contains("..", StringComparison.Ordinal))
        {
            errors["action"] = ["Name the API path being signed, for example /api/v1/execution/forms/{id}/approve."];
        }

        if (request.SemanticAction is null || !SemanticActionPattern().IsMatch(request.SemanticAction))
        {
            errors["semantic_action"] = ["Name the signature's meaning as a namespaced action, for example execution.form.approve."];
        }

        return errors;
    }

    private static bool HasVerifiedStepUpMfa(CredentialCheck check)
    {
        if (check.Amr is { Count: > 0 } && check.Amr.Any(method => MfaAmrValues.Contains(method.Trim())))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(check.Acr))
        {
            return false;
        }

        string acr = check.Acr.Trim();
        if (MfaAcrValues.Contains(acr))
        {
            return true;
        }

        return int.TryParse(acr, out int level) && level >= 2;
    }

    private static bool IsStepUpAuthFresh(DateTimeOffset? authenticatedAt, DateTimeOffset now, TimeSpan maxAge)
    {
        if (authenticatedAt is not { } authTime)
        {
            return false;
        }

        TimeSpan age = now - authTime;
        return age <= maxAge && age >= -GatewaySignatureAssuranceOptions.MaxAllowedFutureSkew;
    }

    private static ProblemHttpResult Problem(int status, string code, string detail) =>
        TypedResults.Problem(
            statusCode: status,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["error"] = code, ["code"] = code });

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z][a-z0-9_]*){1,4}$", RegexOptions.CultureInvariant)]
    private static partial Regex SemanticActionPattern();

    [GeneratedRegex("^[0-9]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex TotpCodePattern();
}
