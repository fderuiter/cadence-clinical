using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Security;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Beacon.Endpoints;

/// <summary>
/// Minimal API route registrations for Cadence Beacon staff and physically isolated participant surfaces.
/// </summary>
public static class BeaconEndpoints
{
    public sealed record RequireReconsentRequest(string TemplateCode, string RequiredRevision, string Reason);

    public sealed record ReasonRequest(string Reason);

    /// <summary>
    /// Maps staff-only Beacon endpoints under <c>/api/v1/beacon</c> guarded by <c>RequireGxPCapability</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapBeaconStaffEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder staff = endpoints.MapGroup("/api/v1/beacon")
            .WithTags("Beacon Staff");

        RouteGroupBuilder staffStudies = staff.MapGroup("/studies/{studyKey:guid}")
            .AddEndpointFilter(new StaffStudyScopeEndpointFilter());

        staffStudies.MapPost("/templates", PinTemplateAsync)
            .RequireGxPCapability("beacon.templates.write")
            .Produces<ConsentTemplateSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        staffStudies.MapGet("/templates", ListTemplatesAsync)
            .RequireGxPCapability("beacon.templates.read")
            .Produces<IReadOnlyList<ConsentTemplateSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        staffStudies.MapPost("/participants/{participantKey:guid}/reconsent", RequireReconsentAsync)
            .RequireGxPCapability("beacon.consent.manage")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        staffStudies.MapPost("/participants/{participantKey:guid}/revoke-eligibility", RevokeEligibilityAsync)
            .RequireGxPCapability("beacon.consent.manage")
            .Produces<ParticipantEligibilityStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        staffStudies.MapGet("/participants/{participantKey:guid}/eligibility", GetStaffEligibilityAsync)
            .RequireGxPCapability("beacon.consent.read")
            .Produces<ParticipantEligibilityStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        staffStudies.MapBeaconStaffEproRoutes();

        staff.MapBeaconCoordinatorFallbackRoutes();
        staff.MapBeaconSubjectRoutes();
        staff.MapBeaconDisclosureAuditRoutes();

        return endpoints;
    }

    /// <summary>
    /// Maps participant-only Beacon endpoints under <c>/api/v1/participant</c> enforcing strict participant scope.
    /// </summary>
    public static IEndpointRouteBuilder MapBeaconParticipantEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder participant = endpoints.MapGroup("/api/v1/participant")
            .WithTags("Beacon Participant")
            .AddEndpointFilter(new ParticipantScopeEndpointFilter());

        participant.MapGet("/studies/{studyKey:guid}/eligibility", GetParticipantEligibilityAsync)
            .Produces<ParticipantEligibilityStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        participant.MapPost("/studies/{studyKey:guid}/consent/comprehension-attempts", SubmitParticipantComprehensionAttemptAsync)
            .Produces<ParticipantComprehensionAttemptOutcome>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        participant.MapPost("/studies/{studyKey:guid}/consent/comprehension", SubmitParticipantComprehensionAttemptAsync)
            .Produces<ParticipantComprehensionAttemptOutcome>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        participant.MapBeaconParticipantConsentRoutes();

        participant.MapPost("/studies/{studyKey:guid}/consent", SubmitParticipantConsentAsync)
            .RequireGxPProductSignature("beacon.consent.capture", static http => http.Request.Path.Value ?? string.Empty)
            .Produces<ParticipantConsentConfirmation>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        participant.MapPost("/studies/{studyKey:guid}/consent/withdraw", WithdrawParticipantConsentAsync)
            .RequireGxPProductSignature("beacon.consent.withdraw", static http => http.Request.Path.Value ?? string.Empty)
            .Produces<ParticipantEligibilityStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        participant.MapPost("/studies/{studyKey:guid}/offline-submissions", ReplayOfflineSubmissionAsync)
            .Produces<OfflineSubmissionResult>(StatusCodes.Status200OK)
            .Produces<OfflineSubmissionResult>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        participant.MapGet("/studies/{studyKey:guid}/offline-submissions", ListOfflineSubmissionsAsync)
            .Produces<IReadOnlyList<OfflineSubmissionResult>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        participant.MapBeaconParticipantEproRoutes();

        return endpoints;
    }

    private static async Task<IResult> PinTemplateAsync(
        Guid studyKey,
        [FromBody] ConsentTemplateSummary request,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        ConsentTemplateSummary pinned = await consentService
            .PinTemplateAsync(caller, caller.TenantId, new ClinicalStudyId(studyKey), request, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(pinned);
    }

    private static async Task<IResult> ListTemplatesAsync(
        Guid studyKey,
        string? locale,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<ConsentTemplateSummary> templates = await consentService
            .ListTemplatesAsync(caller.TenantId, new ClinicalStudyId(studyKey), locale, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(templates);
    }

    private static async Task<IResult> RequireReconsentAsync(
        Guid studyKey,
        Guid participantKey,
        [FromBody] RequireReconsentRequest request,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        await consentService.RequireReconsentAsync(
            caller,
            caller.TenantId,
            new ClinicalStudyId(studyKey),
            new ClinicalParticipantId(participantKey),
            request.TemplateCode,
            request.RequiredRevision,
            request.Reason,
            cancellationToken).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> RevokeEligibilityAsync(
        Guid studyKey,
        Guid participantKey,
        [FromBody] ReasonRequest request,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        ParticipantEligibilityStatus status = await consentService.RevokeEligibilityAsync(
            caller,
            caller.TenantId,
            new ClinicalStudyId(studyKey),
            new ClinicalParticipantId(participantKey),
            request.Reason,
            cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(status);
    }

    private static async Task<IResult> GetStaffEligibilityAsync(
        Guid studyKey,
        Guid participantKey,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        ParticipantEligibilityStatus status = await consentService.GetEligibilityStatusAsync(
            caller.TenantId,
            new ClinicalStudyId(studyKey),
            new ClinicalParticipantId(participantKey),
            cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(status);
    }

    private static async Task<IResult> GetParticipantEligibilityAsync(
        Guid studyKey,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!TryParseParticipantKey(caller, out ClinicalParticipantId participantKey))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden", detail: "Invalid participant subject scope.");
        }

        ParticipantEligibilityStatus status = await consentService.GetEligibilityStatusAsync(
            caller.TenantId,
            new ClinicalStudyId(studyKey),
            participantKey,
            cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(status);
    }

    private static async Task<IResult> SubmitParticipantComprehensionAttemptAsync(
        Guid studyKey,
        [FromBody] ParticipantComprehensionAttemptRequest request,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!TryParseParticipantKey(caller, out ClinicalParticipantId participantKey)
            || request.ParticipantKey != participantKey
            || request.TenantKey != caller.TenantId
            || request.StudyKey != new ClinicalStudyId(studyKey))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Participant comprehension attempt does not match the authenticated participant scope.");
        }

        ParticipantComprehensionAttemptOutcome outcome = await consentService
            .SubmitComprehensionAttemptAsync(caller, request, cancellationToken)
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

    private static async Task<IResult> SubmitParticipantConsentAsync(
        Guid studyKey,
        [FromBody] ParticipantConsentSubmissionRequest request,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!TryParseParticipantKey(caller, out ClinicalParticipantId participantKey)
            || request.ParticipantKey != participantKey
            || request.TenantKey != caller.TenantId
            || request.StudyKey != new ClinicalStudyId(studyKey))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Participant consent submission does not match the authenticated participant scope.");
        }

        string verifiedSignerDisplayName = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        GxPCallerContext attributedCaller = caller with { DisplayName = verifiedSignerDisplayName };

        ParticipantConsentCaptureOutcome outcome = await consentService
            .SubmitConsentAsync(attributedCaller, request, cancellationToken)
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

    private static async Task<IResult> WithdrawParticipantConsentAsync(
        Guid studyKey,
        [FromBody] ReasonRequest request,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!TryParseParticipantKey(caller, out ClinicalParticipantId participantKey))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden", detail: "Invalid participant subject scope.");
        }

        ParticipantEligibilityStatus status = await consentService.WithdrawConsentAsync(
            caller,
            caller.TenantId,
            new ClinicalStudyId(studyKey),
            participantKey,
            request.Reason,
            cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(status);
    }

    private static async Task<IResult> ReplayOfflineSubmissionAsync(
        Guid studyKey,
        [FromBody] OfflineSubmissionEnvelope envelope,
        [FromServices] IBeaconOfflineReplayService replayService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        OfflineSubmissionResult result = await replayService.ProcessOfflineSubmissionAsync(
            caller,
            caller.TenantId,
            new ClinicalStudyId(studyKey),
            envelope,
            cancellationToken).ConfigureAwait(false);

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
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(cursor) && !BeaconCursorCodec.TryDecode(cursor, out _, out _))
        {
            return BeaconCursorCodec.InvalidCursorProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!TryParseParticipantKey(caller, out ClinicalParticipantId participantKey))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden", detail: "Invalid participant subject scope.");
        }

        BeaconPage<OfflineSubmissionResult> page = await replayService
            .ListReceiptsPageAsync(caller.TenantId, new ClinicalStudyId(studyKey), participantKey, limit, cursor, cancellationToken)
            .ConfigureAwait(false);
        BeaconCursorCodec.ApplyPaginationHeaders(httpContext.Response, page.NextCursor, page.HasMore);
        return TypedResults.Ok(page.Items);
    }

    private static bool TryParseParticipantKey(GxPCallerContext caller, out ClinicalParticipantId participantKey)
    {
        if (Guid.TryParse(caller.ParticipantSubject, out Guid parsed) && parsed != Guid.Empty)
        {
            participantKey = new ClinicalParticipantId(parsed);
            return true;
        }

        participantKey = default;
        return false;
    }

    private sealed class ParticipantScopeEndpointFilter : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            IGxPScopeGuard scopeGuard = context.HttpContext.RequestServices.GetRequiredService<IGxPScopeGuard>();
            GxPCallerContext caller = scopeGuard.ResolveCaller(context.HttpContext);
            if (string.IsNullOrWhiteSpace(caller.ActorId))
            {
                return TypedResults.StatusCode(StatusCodes.Status401Unauthorized);
            }

            if (!caller.IsParticipant || caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ParticipantSubject))
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Participant portal routes require an authenticated participant-scoped identity.");
            }

            if (context.HttpContext.Request.RouteValues.ContainsKey("studyKey")
                && (!BeaconRouteStudyKeyResolver.TryGetStudyKey(context.HttpContext, out Guid studyKey)
                    || !BeaconStudyScopeGuard.CanParticipantAccessStudy(caller, studyKey)))
            {
                return BeaconStudyScopeGuard.ScopeDeniedProblem("Participant is not assigned to the requested study.");
            }

            return await next(context).ConfigureAwait(false);
        }
    }
}
