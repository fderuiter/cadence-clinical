using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Time;
using Cadence.Modules.Intelligence.Biometrics;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace Cadence.Modules.Intelligence.Endpoints;

/// <summary>
/// Clinical scope code wrapper used on wire contracts that pass standalone study or site codes
/// into biometric liveness token issuance without duplicating kernel entity identity strings.
/// </summary>
/// <param name="Value">The raw study or site scope code string.</param>
[JsonConverter(typeof(LivenessScopeCodeJsonConverter))]
public readonly record struct LivenessScopeCode(string Value)
{
    /// <summary>Converts a non-null scope string to a <see cref="LivenessScopeCode"/>.</summary>
    /// <param name="value">The scope string.</param>
    public static implicit operator LivenessScopeCode(string value) => new(value);

    /// <summary>Returns the underlying scope code value.</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>JSON converter writing and reading <see cref="LivenessScopeCode"/> as a JSON string.</summary>
public sealed class LivenessScopeCodeJsonConverter : JsonConverter<LivenessScopeCode>
{
    /// <inheritdoc />
    public override LivenessScopeCode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected a JSON string for clinical scope code.");
        }

        return new LivenessScopeCode(reader.GetString() ?? string.Empty);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, LivenessScopeCode value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.Value);
    }
}

/// <summary>Describes <see cref="LivenessScopeCode"/> as a string in generated OpenAPI schemas.</summary>
internal sealed class LivenessScopeCodeOpenApiTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        bool isNullable = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) is not null;
        Type type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
        if (type == typeof(LivenessScopeCode))
        {
            schema.Type = isNullable ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String;
            schema.Format = null;
            schema.Properties?.Clear();
            schema.Required?.Clear();
        }

        return Task.CompletedTask;
    }
}

/// <summary>Request payload for verifying biometric liveness.</summary>
/// <param name="SubjectPseudonym">The participant pseudonym.</param>
/// <param name="VideoFrames">In-memory video frames (base64-encoded PNG, JPEG, or WebP images).</param>
/// <param name="ChallengeId">Optional challenge ID.</param>
/// <param name="FallbackMode">True if using study coordinator video fallback.</param>
/// <param name="StudyId">Optional study scope code bound into the issued liveness token (required for coordinator fallback).</param>
/// <param name="SiteId">Optional site scope code bound into the issued liveness token (required for coordinator fallback).</param>
public sealed record VerifyLivenessRequest(
    [property: JsonPropertyName("subject_pseudonym")] string? SubjectPseudonym,
    [property: JsonPropertyName("video_frames")] List<string>? VideoFrames,
    [property: JsonPropertyName("challenge_id")] string? ChallengeId,
    [property: JsonPropertyName("fallback_mode")] bool FallbackMode = false,
    LivenessScopeCode? StudyId = null,
    LivenessScopeCode? SiteId = null);

/// <summary>Response payload from biometric liveness verification.</summary>
/// <param name="LivenessToken">Signed liveness verification token.</param>
/// <param name="IsLive">True if liveness check passed.</param>
/// <param name="AntiSpoofScore">Calculated anti-spoofing confidence score.</param>
/// <param name="ExpiresAt">Expiration timestamp of the liveness token (15 minutes from issue).</param>
/// <param name="Status">Verification status string.</param>
public sealed record VerifyLivenessResponse(
    [property: JsonPropertyName("liveness_token")] string LivenessToken,
    [property: JsonPropertyName("is_live")] bool IsLive,
    [property: JsonPropertyName("anti_spoof_score")] decimal AntiSpoofScore,
    [property: JsonPropertyName("expires_at")] DateTimeOffset ExpiresAt,
    [property: JsonPropertyName("status")] string Status);

/// <summary>AI Gateway REST endpoints for biometric liveness verification.</summary>
public static partial class BiometricEndpoints
{
    /// <summary>Maximum number of base64 image frames accepted per camera liveness request.</summary>
    public const int MaxFrameCount = 10;

    /// <summary>Maximum decoded byte size per individual video frame (2 MiB).</summary>
    public const int MaxFrameBytes = 2 * 1024 * 1024;

    /// <summary>Maximum cumulative decoded byte size across all frames in one request (8 MiB).</summary>
    public const int MaxTotalFrameBytes = 8 * 1024 * 1024;

    private const string CaptureConsentPermission = "econsent_consent:capture";

    /// <summary>Maps biometric AI gateway routes.</summary>
    /// <param name="app">The endpoint route builder.</param>
    /// <returns>The updated endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapBiometricEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/v1/ai/biometrics")
            .RequireSignedInCaller("Anti-spoof facial liveness verification generates short-lived HMAC signed tokens for consent capture.")
            .RequireTenantScope()
            .WithTags("Biometrics AI Gateway");

        group.MapPost("/verify-liveness", VerifyLivenessAsync)
            .WithName("AiVerifyLiveness")
            .WithSummary("Tests video frame payloads for anti-spoofing in temporary memory and returns signed liveness tokens.")
            .Produces<VerifyLivenessResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesKernelErrors(KernelErrors.ActorUnresolved, IntelligenceErrors.BiometricLivenessUnavailable);

        return app;
    }

    /// <summary>Processes video frame payloads for anti-spoofing in temporary memory and generates scope-bound signed liveness tokens.</summary>
    /// <param name="request">The biometric liveness verification payload.</param>
    /// <param name="httpContext">The active HTTP context carrying the verified caller identity and tenant scope.</param>
    /// <param name="livenessOptions">Configured biometric liveness HMAC signing key options.</param>
    /// <param name="clock">Injected wall clock.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <param name="livenessVerifier">Trusted server-side anti-spoofing liveness verifier port.</param>
    /// <returns>An HTTP result containing either the signed liveness token or an error problem response.</returns>
    public static async Task<IResult> VerifyLivenessAsync(
        VerifyLivenessRequest request,
        HttpContext httpContext,
        IOptions<BiometricLivenessOptions> livenessOptions,
        IClock clock,
        CancellationToken cancellationToken,
        [FromServices] IBiometricLivenessVerifier? livenessVerifier = null)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(livenessOptions);
        ArgumentNullException.ThrowIfNull(clock);
        cancellationToken.ThrowIfCancellationRequested();

        if (ClinicalScopeGuard.RequireTenant(httpContext, out string tenantId) is { } tenantDenied)
        {
            return tenantDenied;
        }

        var principal = ClinicalScopeGuard.ResolvePrincipal(httpContext);
        if (principal is null || string.IsNullOrWhiteSpace(principal.UserId))
        {
            return ClinicalScopeGuard.Forbidden(
                ClinicalScopeGuard.TenantAccessDeniedDetail,
                conditionCode: RbacExplanationBuilder.TenantScopeCondition);
        }

        string issuerId = principal.UserId.Trim();
        string? requestedStudyId = NormalizeScopeCode(request?.StudyId);
        string? requestedSiteId = NormalizeScopeCode(request?.SiteId);
        bool isFallback = request?.FallbackMode ?? false;

        bool canCaptureConsent = PermissionMatrix.HasPermission(principal, CaptureConsentPermission);
        var normalizedRoles = RoleNormalization.GetNormalizedRoles(principal.Roles.Concat(principal.RawRoles));
        bool isSubjectCaller = normalizedRoles.Contains(RoleNormalization.ROLE_SUBJECT, StringComparer.OrdinalIgnoreCase);

        if (isFallback)
        {
            if (!canCaptureConsent)
            {
                return ClinicalScopeGuard.Forbidden(
                    "Coordinator biometric liveness fallback requires econsent_consent:capture permission.",
                    conditionCode: RbacExplanationBuilder.RoleCondition);
            }

            if (ClinicalScopeGuard.RequireAnyStudyAndSiteScope(httpContext) is { } fallbackCallerScopeDenied)
            {
                return fallbackCallerScopeDenied;
            }

            if (ClinicalScopeGuard.RequireStudyAndSite(httpContext, requestedStudyId, requestedSiteId) is { } fallbackScopeDenied)
            {
                return fallbackScopeDenied;
            }

            if (string.IsNullOrWhiteSpace(requestedSiteId))
            {
                return ClinicalScopeGuard.Forbidden(
                    ClinicalScopeGuard.SiteAccessDeniedDetail,
                    conditionCode: RbacExplanationBuilder.SiteScopeCondition);
            }
        }
        else if (!canCaptureConsent && !isSubjectCaller)
        {
            return ClinicalScopeGuard.Forbidden(
                "Biometric liveness verification requires econsent_consent:capture permission or a matching participant identity.",
                conditionCode: RbacExplanationBuilder.RoleCondition);
        }

        if (request is null || string.IsNullOrWhiteSpace(request.SubjectPseudonym))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["subject_pseudonym"] = ["SubjectPseudonym is required."]
            });
        }

        string subject = request.SubjectPseudonym.Trim();

        if (!isFallback)
        {
            if (canCaptureConsent)
            {
                if (ClinicalScopeGuard.RequireAnyStudyAndSiteScope(httpContext) is { } callerScopeDenied)
                {
                    return callerScopeDenied;
                }

                if (requestedStudyId is not null
                    && ClinicalScopeGuard.RequireStudy(httpContext, requestedStudyId) is { } studyDenied)
                {
                    return studyDenied;
                }

                if (requestedSiteId is not null
                    && ClinicalScopeGuard.RequireSite(httpContext, requestedSiteId) is { } siteDenied)
                {
                    return siteDenied;
                }
            }
            else
            {
                if (!string.Equals(issuerId, subject, StringComparison.Ordinal))
                {
                    return ClinicalScopeGuard.Forbidden(
                        "Participants may only verify biometric liveness for their own subject pseudonym.",
                        conditionCode: RbacExplanationBuilder.RoleCondition);
                }

                if (requestedStudyId is not null
                    && ClinicalScopeGuard.RequireStudy(httpContext, requestedStudyId) is { } subjectStudyDenied)
                {
                    return subjectStudyDenied;
                }

                if (requestedSiteId is not null
                    && ClinicalScopeGuard.RequireSite(httpContext, requestedSiteId) is { } subjectSiteDenied)
                {
                    return subjectSiteDenied;
                }
            }
        }

        DateTimeOffset now = clock.UtcNow;
        DateTimeOffset expiresAt = now.Add(BiometricLivenessTokenService.MaxLifetime);

        // Process frames strictly in temporary memory; raw frames are never persisted or logged.
        decimal score;
        if (isFallback)
        {
            score = 0.92m;
        }
        else
        {
            var frames = request.VideoFrames;
            if (frames is null || frames.Count == 0)
            {
                return TypedResults.BadRequest(new VerifyLivenessResponse(
                    LivenessToken: string.Empty,
                    IsLive: false,
                    AntiSpoofScore: 0.15m,
                    ExpiresAt: now,
                    Status: "REJECTED"));
            }

            if (frames.Count > MaxFrameCount)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["video_frames"] = [$"At most {MaxFrameCount} video frames are permitted per liveness check."]
                });
            }

            var rentedBuffers = new List<byte[]>(frames.Count);
            var decodedFrames = new List<BiometricFrameInput>(frames.Count);
            try
            {
                if (!TryDecodeAndValidateVideoFramesInMemory(frames, rentedBuffers, decodedFrames, out string frameValidationError))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["video_frames"] = [frameValidationError]
                    });
                }

                var verifier = livenessVerifier ?? httpContext.RequestServices?.GetService<IBiometricLivenessVerifier>();
                if (verifier is null)
                {
                    return KernelErrorEndpoints.Problem(IntelligenceErrors.BiometricLivenessUnavailable);
                }

                var check = new BiometricLivenessCheck(
                    SubjectPseudonym: subject,
                    TenantScope: tenantId,
                    ChallengeId: request.ChallengeId,
                    Frames: decodedFrames,
                    StudyScope: requestedStudyId is null ? (LivenessScopeCode?)null : new LivenessScopeCode(requestedStudyId),
                    SiteScope: requestedSiteId is null ? (LivenessScopeCode?)null : new LivenessScopeCode(requestedSiteId));

                BiometricLivenessVerdict verdict = await verifier.VerifyAsync(check, cancellationToken);
                if (verdict.Status == BiometricLivenessVerdictStatus.Unavailable)
                {
                    return KernelErrorEndpoints.Problem(IntelligenceErrors.BiometricLivenessUnavailable);
                }

                if (!verdict.IsVerified)
                {
                    decimal rejectedScore = Math.Clamp(verdict.AntiSpoofScore, 0m, 1m);
                    return TypedResults.BadRequest(new VerifyLivenessResponse(
                        LivenessToken: string.Empty,
                        IsLive: false,
                        AntiSpoofScore: rejectedScore,
                        ExpiresAt: now,
                        Status: "REJECTED"));
                }

                score = verdict.AntiSpoofScore;
            }
            finally
            {
                foreach (byte[] rentedBuffer in rentedBuffers)
                {
                    CryptographicOperations.ZeroMemory(rentedBuffer);
                    ArrayPool<byte>.Shared.Return(rentedBuffer, clearArray: false);
                }
            }
        }

        string mode = isFallback
            ? BiometricLivenessTokenService.CoordinatorFallbackMode
            : BiometricLivenessTokenService.CameraMode;
        byte[] livenessSecret = livenessOptions.Value.DecodeKey();

        string token = BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: subject,
            antiSpoofScore: score,
            isLive: true,
            mode: mode,
            secret: livenessSecret,
            now: now,
            lifetime: BiometricLivenessTokenService.MaxLifetime,
            tenantId: tenantId,
            issuerId: issuerId,
            studyId: requestedStudyId,
            siteId: requestedSiteId);

        var response = new VerifyLivenessResponse(
            LivenessToken: token,
            IsLive: true,
            AntiSpoofScore: score,
            ExpiresAt: expiresAt,
            Status: "VERIFIED");

        return TypedResults.Ok(response);
    }

    private static string? NormalizeScopeCode(LivenessScopeCode? scopeCode) =>
        scopeCode is { Value: { Length: > 0 } raw } && !string.IsNullOrWhiteSpace(raw)
            ? raw.Trim()
            : null;
}
