using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Beacon.Endpoints;

/// <summary>
/// Participant-scoped consent template retrieval and biometric liveness proxy route registrations
/// mounted under <c>/api/v1/participant</c>.
/// </summary>
internal static class BeaconParticipantConsentEndpoints
{
    public static RouteGroupBuilder MapBeaconParticipantConsentRoutes(this RouteGroupBuilder participant)
    {
        ArgumentNullException.ThrowIfNull(participant);

        participant.MapGet("/studies/{studyKey:guid}/consent/template", GetParticipantConsentTemplateAsync)
            .Produces<ParticipantConsentTemplate>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        participant.MapPost("/studies/{studyKey:guid}/consent/liveness", VerifyParticipantLivenessAsync)
            .Produces<ParticipantLivenessVerificationOutcome>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return participant;
    }

    private static async Task<IResult> GetParticipantConsentTemplateAsync(
        Guid studyKey,
        string? locale,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!Guid.TryParse(caller.ParticipantSubject, out Guid parsed) || parsed == Guid.Empty)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Invalid participant subject scope.");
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

    private static async Task<IResult> VerifyParticipantLivenessAsync(
        Guid studyKey,
        [FromBody] ParticipantLivenessVerificationRequest request,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!Guid.TryParse(caller.ParticipantSubject, out Guid parsed)
            || parsed == Guid.Empty
            || request.ParticipantKey != new ClinicalParticipantId(parsed)
            || request.TenantKey != caller.TenantId
            || request.StudyKey != new ClinicalStudyId(studyKey))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Participant liveness verification request does not match the authenticated participant scope.");
        }

        ParticipantLivenessVerificationOutcome outcome = await consentService
            .VerifyParticipantLivenessAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);

        return MapLivenessResult(outcome);
    }

    internal static IResult MapLivenessResult(ParticipantLivenessVerificationOutcome outcome)
    {
        if (outcome.IsLive && !string.IsNullOrWhiteSpace(outcome.LivenessToken))
        {
            return TypedResults.Ok(outcome);
        }

        int statusCode = outcome.FailureCode switch
        {
            "BEACON.SCOPE_DENIED" or "BEACON.CONSENT_WITHDRAWN" or "BEACON.PARTICIPANT_INELIGIBLE" => StatusCodes.Status403Forbidden,
            "BEACON.PARTICIPANT_NOT_ENROLLED" or "BEACON.LIVENESS_FALLBACK_NOT_FOUND" => StatusCodes.Status404NotFound,
            "BEACON.LIVENESS_FALLBACK_EXPIRED" or "BEACON.LIVENESS_FALLBACK_ALREADY_CONSUMED" => StatusCodes.Status409Conflict,
            "BEACON.LIVENESS_UNAVAILABLE" => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status400BadRequest,
        };

        return TypedResults.Problem(
            statusCode: statusCode,
            title: outcome.FailureCode ?? "BEACON.LIVENESS_FAILED",
            detail: outcome.FailureDetail ?? "Biometric liveness verification failed.",
            extensions: new Dictionary<string, object?>
            {
                ["is_live"] = outcome.IsLive,
                ["anti_spoof_score"] = outcome.AntiSpoofScore,
                ["status"] = outcome.Status,
            });
    }
}
