using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Security;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Beacon.Endpoints;

/// <summary>
/// Internal-only participant endpoint group hosted on <c>Cadence.Platform.Host</c> behind
/// <see cref="BeaconInternalEdgeDefaults.Scheme"/> HMAC authentication.
/// </summary>
public static class BeaconInternalParticipantEndpoints
{
    private const int MaxSigTokenBatchSize = 16;
    private const int MaxSigTokenIdLength = 96;
    private const string ParticipantSigTokenPrefix = "participant-sig:";

    /// <summary>
    /// Maps <c>/internal/v1/beacon/participant/*</c> for mediated calls from <c>Cadence.Beacon.Portal</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapBeaconInternalParticipantEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup(BeaconInternalEdgeProtocol.InternalRoutePrefix)
            .WithTags("Beacon Internal Participant")
            .ExcludeFromDescription()
            .RequireAuthorization(policy => policy
                .AddAuthenticationSchemes(BeaconInternalEdgeDefaults.Scheme)
                .RequireAuthenticatedUser());

        group.MapGet("/context", GetParticipantContextAsync);
        group.MapGet("/studies/{studyKey:guid}/eligibility", GetParticipantEligibilityAsync);
        group.MapGet("/studies/{studyKey:guid}/consent/template", GetConsentTemplateAsync);
        group.MapPost("/studies/{studyKey:guid}/consent/comprehension-attempts", SubmitComprehensionAttemptAsync);
        group.MapPost("/studies/{studyKey:guid}/consent/comprehension", SubmitComprehensionAttemptAsync);
        group.MapPost("/studies/{studyKey:guid}/consent/liveness", VerifyLivenessAsync);
        group.MapPost("/studies/{studyKey:guid}/consent", SubmitConsentAsync);
        group.MapPost("/studies/{studyKey:guid}/consent/withdraw", WithdrawConsentAsync);
        group.MapPost("/studies/{studyKey:guid}/offline-submissions", ReplayOfflineSubmissionAsync);
        group.MapGet("/studies/{studyKey:guid}/offline-submissions", ListOfflineSubmissionsAsync);
        group.MapPost("/studies/{studyKey:guid}/epro/submissions", SubmitEproAsync);
        group.MapGet("/studies/{studyKey:guid}/epro/submissions", ListEproAsync);
        group.MapPost($"/{BeaconInternalEdgeProtocol.SigTokenConsumeSubPath}", ConsumeSigTokensAsync);

        return endpoints;
    }

    private static async Task<IResult> GetParticipantContextAsync(
        [FromServices] BeaconEligibilityGate eligibilityGate,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        var studies = new HashSet<Guid>();
        var sites = new HashSet<Guid>();
        bool hasWildcardStudy = false;

        foreach (string study in caller.AssignedStudies)
        {
            if (string.Equals(study, "*", StringComparison.Ordinal))
            {
                hasWildcardStudy = true;
            }
            else if (Guid.TryParse(study, out Guid studyGuid) && studyGuid != Guid.Empty)
            {
                studies.Add(studyGuid);
            }
        }

        foreach (string site in caller.AssignedSites)
        {
            if (Guid.TryParse(site, out Guid siteGuid) && siteGuid != Guid.Empty)
            {
                sites.Add(siteGuid);
            }
        }

        if (hasWildcardStudy || studies.Count == 0 || sites.Count == 0)
        {
            (IReadOnlyList<Guid> resolvedStudies, IReadOnlyList<Guid> resolvedSites) =
                await eligibilityGate.ResolveParticipantContextScopesAsync(caller.TenantId, participantKey, cancellationToken)
                    .ConfigureAwait(false);
            if (hasWildcardStudy || studies.Count == 0)
            {
                foreach (Guid s in resolvedStudies)
                {
                    studies.Add(s);
                }
            }

            if (sites.Count == 0)
            {
                foreach (Guid s in resolvedSites)
                {
                    sites.Add(s);
                }
            }
        }

        return TypedResults.Ok(new EdgeParticipantContextResponse(
            TenantId: new TenantId(caller.TenantId.Value),
            ParticipantId: new ParticipantId(participantKey.Value),
            AssignedStudies: studies.OrderBy(static g => g).ToArray(),
            AssignedSites: sites.OrderBy(static g => g).ToArray()));
    }

    private static async Task<IResult> GetParticipantEligibilityAsync(
        Guid studyKey,
        [FromServices] IBeaconConsentService consentService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        ParticipantEligibilityStatus status = await consentService
            .GetEligibilityStatusAsync(caller.TenantId, new ClinicalStudyId(studyKey), participantKey, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(status);
    }

    private static async Task<IResult> GetConsentTemplateAsync(
        Guid studyKey,
        string? locale,
        [FromServices] IBeaconConsentService consentService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out _))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        ParticipantConsentTemplate? template = await consentService
            .GetParticipantConsentTemplateAsync(caller, caller.TenantId, new ClinicalStudyId(studyKey), locale, cancellationToken)
            .ConfigureAwait(false);

        if (template is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "BEACON.TEMPLATE_NOT_FOUND",
                detail: "No localized consent template is currently pinned for this study.");
        }

        return TypedResults.Ok(template);
    }

    private static async Task<IResult> VerifyLivenessAsync(
        Guid studyKey,
        [FromBody] ParticipantLivenessVerificationRequest request,
        [FromServices] IBeaconConsentService consentService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var routeStudyKey = new ClinicalStudyId(studyKey);
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey)
            || (!request.ParticipantKey.IsEmpty && request.ParticipantKey != participantKey)
            || (!request.TenantKey.IsEmpty && request.TenantKey != caller.TenantId)
            || (!request.StudyKey.IsEmpty && request.StudyKey != routeStudyKey))
        {
            return ForbiddenScope("Participant liveness verification request does not match the authenticated participant scope.");
        }

        ParticipantLivenessVerificationRequest normalized = request with
        {
            TenantKey = caller.TenantId,
            StudyKey = routeStudyKey,
            ParticipantKey = participantKey,
        };

        ParticipantLivenessVerificationOutcome outcome = await consentService
            .VerifyParticipantLivenessAsync(caller, normalized, cancellationToken)
            .ConfigureAwait(false);

        return BeaconParticipantConsentEndpoints.MapLivenessResult(outcome);
    }

    private static async Task<IResult> SubmitComprehensionAttemptAsync(
        Guid studyKey,
        [FromBody] ParticipantComprehensionAttemptRequest request,
        [FromServices] IBeaconConsentService consentService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var routeStudyKey = new ClinicalStudyId(studyKey);
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey)
            || (!request.ParticipantKey.IsEmpty && request.ParticipantKey != participantKey)
            || (!request.TenantKey.IsEmpty && request.TenantKey != caller.TenantId)
            || (!request.StudyKey.IsEmpty && request.StudyKey != routeStudyKey))
        {
            return ForbiddenScope("Participant comprehension attempt does not match the authenticated participant scope.");
        }

        ParticipantComprehensionAttemptRequest normalized = request with
        {
            TenantKey = caller.TenantId,
            StudyKey = routeStudyKey,
            ParticipantKey = participantKey,
        };

        ParticipantComprehensionAttemptOutcome outcome = await consentService
            .SubmitComprehensionAttemptAsync(caller, normalized, cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Passed)
        {
            return TypedResults.Ok(outcome);
        }

        int statusCode = outcome.FailureCode switch
        {
            "BEACON.SCOPE_DENIED" or "BEACON.CONSENT_WITHDRAWN" or "BEACON.PARTICIPANT_INELIGIBLE" => StatusCodes.Status403Forbidden,
            "BEACON.COMPREHENSION_FAILED" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };

        return TypedResults.Problem(
            statusCode: statusCode,
            title: outcome.FailureCode ?? "BEACON.COMPREHENSION_INVALID",
            detail: outcome.FailureDetail ?? "Comprehension attempt rejected.",
            extensions: new Dictionary<string, object?>
            {
                ["score"] = outcome.Score,
                ["minimum_required_score"] = outcome.MinimumRequiredScore,
                ["remediation_required"] = outcome.RemediationRequired,
            });
    }

    private static async Task<IResult> SubmitConsentAsync(
        Guid studyKey,
        [FromBody] ParticipantConsentSubmissionRequest request,
        [FromServices] IBeaconConsentService consentService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(BeaconInternalEdgeContext.ResolveVerifiedSigTokenId(httpContext)))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "Consent capture requires a verified single-use step-up signature token.");
        }

        var routeStudyKey = new ClinicalStudyId(studyKey);
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey)
            || (!request.ParticipantKey.IsEmpty && request.ParticipantKey != participantKey)
            || (!request.TenantKey.IsEmpty && request.TenantKey != caller.TenantId)
            || (!request.StudyKey.IsEmpty && request.StudyKey != routeStudyKey))
        {
            return ForbiddenScope("Participant consent submission does not match the authenticated participant scope.");
        }

        ParticipantConsentSubmissionRequest normalized = request with
        {
            TenantKey = caller.TenantId,
            StudyKey = routeStudyKey,
            ParticipantKey = participantKey,
        };

        ParticipantConsentCaptureOutcome outcome = await consentService
            .SubmitConsentAsync(caller, normalized, cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Succeeded && outcome.Confirmation is not null)
        {
            return TypedResults.Ok(outcome.Confirmation);
        }

        int statusCode = outcome.FailureCode switch
        {
            "BEACON.SCOPE_DENIED" or "BEACON.CONSENT_WITHDRAWN" or "BEACON.PARTICIPANT_INELIGIBLE" => StatusCodes.Status403Forbidden,
            "BEACON.COMPREHENSION_FAILED" or "BEACON.COMPREHENSION_REPLAYED" or "BEACON.LIVENESS_REPLAYED" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };

        return TypedResults.Problem(
            statusCode: statusCode,
            title: outcome.FailureCode ?? "BEACON.CONSENT_REJECTED",
            detail: outcome.FailureDetail ?? "Consent submission rejected.");
    }

    private static async Task<IResult> WithdrawConsentAsync(
        Guid studyKey,
        [FromBody] BeaconEndpoints.ReasonRequest request,
        [FromServices] IBeaconConsentService consentService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(BeaconInternalEdgeContext.ResolveVerifiedSigTokenId(httpContext)))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "Consent withdrawal requires a verified single-use step-up signature token.");
        }

        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        ParticipantEligibilityStatus status = await consentService
            .WithdrawConsentAsync(caller, caller.TenantId, new ClinicalStudyId(studyKey), participantKey, request.Reason, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(status);
    }

    private static async Task<IResult> ReplayOfflineSubmissionAsync(
        Guid studyKey,
        [FromBody] OfflineSubmissionEnvelope envelope,
        [FromServices] IBeaconOfflineReplayService replayService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out _))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        OfflineSubmissionResult result = await replayService
            .ProcessOfflineSubmissionAsync(caller, caller.TenantId, new ClinicalStudyId(studyKey), envelope, cancellationToken)
            .ConfigureAwait(false);

        if (result.Accepted)
        {
            return result.WasDuplicateReplay
                ? TypedResults.Ok(result)
                : TypedResults.Created($"/api/v1/participant/studies/{studyKey:D}/offline-submissions/{result.ReceiptId:D}", result);
        }

        return TypedResults.Problem(
            statusCode: result.StatusCode,
            title: result.DenialCode ?? "BEACON.OFFLINE_DENIED",
            detail: result.DenialDetail ?? "Offline submission rejected.");
    }

    private static async Task<IResult> ListOfflineSubmissionsAsync(
        Guid studyKey,
        [FromServices] IBeaconOfflineReplayService replayService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        IReadOnlyList<OfflineSubmissionResult> receipts = await replayService
            .ListReceiptsAsync(caller.TenantId, new ClinicalStudyId(studyKey), participantKey, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(receipts);
    }

    private static async Task<IResult> SubmitEproAsync(
        Guid studyKey,
        [FromBody] BeaconEproSubmissionRequest request,
        [FromServices] IBeaconEproIngestionService eproService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? verifiedSigTokenId = BeaconInternalEdgeContext.ResolveVerifiedSigTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(verifiedSigTokenId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "Online ePRO submission requires a verified single-use step-up signature token.");
        }

        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out _))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        BeaconEproIngestionResult result = await eproService
            .IngestSubmissionAsync(caller, caller.TenantId, new ClinicalStudyId(studyKey), request, verifiedSigTokenId, cancellationToken)
            .ConfigureAwait(false);

        if (result.Accepted)
        {
            return result.WasDuplicateReplay
                ? TypedResults.Ok(result)
                : TypedResults.Created($"/api/v1/participant/studies/{studyKey:D}/epro/submissions/{result.RecordId:D}", result);
        }

        if (result.StatusCode == StatusCodes.Status202Accepted)
        {
            return TypedResults.Accepted($"/api/v1/participant/studies/{studyKey:D}/epro/submissions/{result.RecordId:D}", result);
        }

        return TypedResults.Problem(
            statusCode: result.StatusCode,
            title: result.DenialCode ?? "BEACON.EPRO_DENIED",
            detail: result.DenialDetail ?? "ePRO submission rejected.");
    }

    private static async Task<IResult> ListEproAsync(
        Guid studyKey,
        [FromServices] IBeaconEproIngestionService eproService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        IReadOnlyList<BeaconEproSubmissionSummary> items = await eproService
            .ListSubmissionsAsync(caller.TenantId, new ClinicalStudyId(studyKey), participantKey, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(items);
    }

    private static async Task<IResult> ConsumeSigTokensAsync(
        [FromBody] EdgeSigTokenConsumeRequest request,
        [FromServices] IGxPSingleUseTokenStore sigTokenUseStore,
        [FromServices] IClock clock,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryResolveParticipant(httpContext, out _, out _))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        if (request.Uses is null || request.Uses.Count == 0 || request.Uses.Count > MaxSigTokenBatchSize)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "INVALID_SIG_TOKEN_BATCH",
                detail: $"Signature token consumption requires between 1 and {MaxSigTokenBatchSize} token entries.");
        }

        DateTimeOffset now = clock.UtcNow;
        DateTimeOffset maxRetainUntil = now + BeaconInternalEdgeProtocol.SigTokenMaxRetention;
        var prefixedUses = new List<(string TokenId, DateTimeOffset RetainUntil)>(request.Uses.Count);
        foreach (EdgeSigTokenConsumeItem item in request.Uses)
        {
            if (string.IsNullOrWhiteSpace(item.TokenId))
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "INVALID_SIG_TOKEN_ID",
                    detail: "Signature token identifier must be non-empty.");
            }

            string trimmedTokenId = item.TokenId.Trim();
            if (trimmedTokenId.Length > MaxSigTokenIdLength)
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "INVALID_SIG_TOKEN_ID",
                    detail: $"Signature token identifier must not exceed {MaxSigTokenIdLength} characters.");
            }

            if (item.RetainUntil <= now || item.RetainUntil > maxRetainUntil)
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "INVALID_SIG_TOKEN_RETENTION",
                    detail: $"Signature token retain_until must be in the future and no more than {(int)BeaconInternalEdgeProtocol.SigTokenMaxRetention.TotalSeconds} seconds ahead.");
            }

            prefixedUses.Add((ParticipantSigTokenPrefix + trimmedTokenId, item.RetainUntil));
        }

        bool recorded = await sigTokenUseStore
            .TryRecordFirstUseBatchAsync(prefixedUses, cancellationToken)
            .ConfigureAwait(false);
        if (!recorded)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "SIG_TOKEN_REPLAYED",
                detail: "Signature token has already been consumed.");
        }

        return TypedResults.Ok(new { consumed = prefixedUses.Count });
    }

    private static bool TryResolveParticipant(
        HttpContext httpContext,
        out GxPCallerContext caller,
        out ClinicalParticipantId participantKey)
    {
        GxPCallerContext? resolved = BeaconInternalEdgeContext.ResolveCaller(httpContext);
        if (resolved is not null
            && Guid.TryParse(resolved.ParticipantSubject, out Guid parsed)
            && parsed != Guid.Empty)
        {
            caller = resolved;
            participantKey = new ClinicalParticipantId(parsed);
            return true;
        }

        caller = default!;
        participantKey = default;
        return false;
    }

    private static IResult ForbiddenScope(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden", detail: detail);
}
