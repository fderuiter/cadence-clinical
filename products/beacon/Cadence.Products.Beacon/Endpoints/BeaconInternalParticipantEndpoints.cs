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
public static partial class BeaconInternalParticipantEndpoints
{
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
        group.MapPost($"/{BeaconInternalEdgeProtocol.SigTokenConsumeSubPath}", ConsumeSigTokensAsync);

        RouteGroupBuilder studyScoped = group.MapGroup("/studies/{studyKey:guid}")
            .AddEndpointFilter(new InternalParticipantStudyScopeEndpointFilter());

        studyScoped.MapGet("/eligibility", GetParticipantEligibilityAsync);
        studyScoped.MapGet("/consent/template", GetConsentTemplateAsync);
        studyScoped.MapPost("/consent/comprehension-attempts", SubmitComprehensionAttemptAsync);
        studyScoped.MapPost("/consent/comprehension", SubmitComprehensionAttemptAsync);
        studyScoped.MapPost("/consent/liveness", VerifyLivenessAsync);
        studyScoped.MapPost("/consent/liveness/coordinator-fallback/claim", ClaimCoordinatorLivenessFallbackAsync);
        studyScoped.MapPost("/consent", SubmitConsentAsync);
        studyScoped.MapPost("/consent/withdraw", WithdrawConsentAsync);
        studyScoped.MapPost("/offline-submissions", ReplayOfflineSubmissionAsync);
        studyScoped.MapGet("/offline-submissions", ListOfflineSubmissionsAsync);
        studyScoped.MapPost("/epro/submissions", SubmitEproAsync);
        studyScoped.MapGet("/epro/submissions", ListEproAsync);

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

        (IReadOnlyList<Guid> resolvedStudies, IReadOnlyList<Guid> resolvedSites, IReadOnlyList<EdgeParticipantStudyAssignment> resolvedAssignments) =
            await eligibilityGate.ResolveParticipantContextScopesAsync(caller.TenantId, participantKey, cancellationToken)
                .ConfigureAwait(false);

        var assignmentMap = new Dictionary<Guid, Guid?>();
        foreach (EdgeParticipantStudyAssignment assignment in resolvedAssignments)
        {
            assignmentMap[assignment.StudyId.Value] = assignment.SiteId?.Value;
        }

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

        // Only keep durable assignments authorized for the caller's explicit studies (unless wildcard/empty).
        List<EdgeParticipantStudyAssignment> finalAssignments = [];
        foreach (Guid studyGuid in studies.OrderBy(static g => g))
        {
            if (assignmentMap.TryGetValue(studyGuid, out Guid? pairedSite))
            {
                finalAssignments.Add(new EdgeParticipantStudyAssignment(
                    new StudyId(studyGuid),
                    pairedSite.HasValue ? new SiteId(pairedSite.Value) : null));
            }
            else
            {
                // Unambiguous single-site claim fallback when no durable row exists yet for a claimed study.
                Guid? singleClaimedSite = studies.Count == 1 && sites.Count == 1 ? sites.First() : null;
                finalAssignments.Add(new EdgeParticipantStudyAssignment(
                    new StudyId(studyGuid),
                    singleClaimedSite.HasValue ? new SiteId(singleClaimedSite.Value) : null));
            }
        }

        return TypedResults.Ok(new EdgeParticipantContextResponse(
            TenantId: new TenantId(caller.TenantId.Value),
            ParticipantId: new ParticipantId(participantKey.Value),
            AssignedStudies: studies.OrderBy(static g => g).ToArray(),
            AssignedSites: sites.OrderBy(static g => g).ToArray(),
            StudyAssignments: finalAssignments));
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

    private static async Task<IResult> ClaimCoordinatorLivenessFallbackAsync(
        Guid studyKey,
        [FromServices] IBeaconConsentService consentService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        ParticipantLivenessVerificationOutcome outcome = await consentService
            .ClaimCoordinatorLivenessFallbackAsync(caller, caller.TenantId, new ClinicalStudyId(studyKey), participantKey, cancellationToken)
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
        [FromServices] IGxPSingleUseTokenStore sigTokenUseStore,
        [FromServices] IClock clock,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!IsValidSigTokenId(BeaconInternalEdgeContext.ResolveVerifiedSigTokenId(httpContext), out _))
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

        (bool accepted, string verifiedSigTokenId, IResult? failureResult) = await TryConsumeAppliedSigTokenAsync(
            httpContext,
            caller.TenantId,
            sigTokenUseStore,
            clock,
            "Consent capture requires a verified single-use step-up signature token.",
            cancellationToken).ConfigureAwait(false);
        if (!accepted)
        {
            return failureResult!;
        }

        ParticipantConsentSubmissionRequest normalized = request with
        {
            TenantKey = caller.TenantId,
            StudyKey = routeStudyKey,
            ParticipantKey = participantKey,
        };

        ParticipantConsentCaptureOutcome outcome = await consentService
            .SubmitConsentAsync(caller, normalized, cancellationToken, verifiedSigTokenId)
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
        [FromServices] IGxPSingleUseTokenStore sigTokenUseStore,
        [FromServices] IClock clock,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!IsValidSigTokenId(BeaconInternalEdgeContext.ResolveVerifiedSigTokenId(httpContext), out _))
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

        (bool accepted, string verifiedSigTokenId, IResult? failureResult) = await TryConsumeAppliedSigTokenAsync(
            httpContext,
            caller.TenantId,
            sigTokenUseStore,
            clock,
            "Consent withdrawal requires a verified single-use step-up signature token.",
            cancellationToken).ConfigureAwait(false);
        if (!accepted)
        {
            return failureResult!;
        }

        ParticipantEligibilityStatus status = await consentService
            .WithdrawConsentAsync(caller, caller.TenantId, new ClinicalStudyId(studyKey), participantKey, request.Reason, cancellationToken, verifiedSigTokenId)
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
        int? limit,
        string? cursor,
        [FromServices] IBeaconOfflineReplayService replayService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(cursor) && !BeaconCursorCodec.TryDecode(cursor, out _, out _))
        {
            return BeaconCursorCodec.InvalidCursorProblem();
        }

        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        BeaconPage<OfflineSubmissionResult> page = await replayService
            .ListReceiptsPageAsync(caller.TenantId, new ClinicalStudyId(studyKey), participantKey, limit, cursor, cancellationToken)
            .ConfigureAwait(false);
        BeaconCursorCodec.ApplyPaginationHeaders(httpContext.Response, page.NextCursor, page.HasMore);
        return TypedResults.Ok(page.Items);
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
        int? limit,
        string? cursor,
        [FromServices] IBeaconEproIngestionService eproService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(cursor) && !BeaconCursorCodec.TryDecode(cursor, out _, out _))
        {
            return BeaconCursorCodec.InvalidCursorProblem();
        }

        if (!TryResolveParticipant(httpContext, out GxPCallerContext caller, out ClinicalParticipantId participantKey))
        {
            return ForbiddenScope("Invalid participant subject scope.");
        }

        BeaconPage<BeaconEproSubmissionSummary> page = await eproService
            .ListSubmissionsPageAsync(caller.TenantId, new ClinicalStudyId(studyKey), participantKey, limit, cursor, cancellationToken)
            .ConfigureAwait(false);
        BeaconCursorCodec.ApplyPaginationHeaders(httpContext.Response, page.NextCursor, page.HasMore);
        return TypedResults.Ok(page.Items);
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
