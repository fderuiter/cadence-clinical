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
/// Staff-authenticated coordinator fallback liveness endpoint under <c>/api/v1/beacon</c>.
/// </summary>
/// <remarks>
/// Coordinator liveness fallback is an in-person, site-level identity attestation and intentionally
/// enforces a narrower site check than read/subject endpoints: the caller must hold an explicit site
/// assignment (<c>AssignedSites</c> containing the participant's server-resolved enrolled site or <c>"*"</c>).
/// Study-wide staff with <c>AssignedStudies = ["*"]</c> and an empty <c>AssignedSites</c> set are
/// deliberately denied (<c>403 Forbidden</c>).
/// </remarks>
public static class BeaconCoordinatorFallbackEndpoints
{
    /// <summary>Request payload for staff coordinator liveness fallback issuance.</summary>
    public sealed record CoordinatorFallbackBody(
        Guid SiteKey,
        string Reason,
        Guid? TenantKey = null);

    /// <summary>
    /// Maps coordinator liveness fallback routes onto the Beacon staff route group.
    /// Requires <c>beacon.consent.manage</c>, study access, server-verified participant enrollment,
    /// and an explicit site assignment in <c>AssignedSites</c> (empty <c>AssignedSites</c> with
    /// study-wide <c>"*"</c> is intentionally rejected).
    /// </summary>
    public static RouteGroupBuilder MapBeaconCoordinatorFallbackRoutes(this RouteGroupBuilder staff)
    {
        ArgumentNullException.ThrowIfNull(staff);

        staff.MapPost(
                "/studies/{studyKey:guid}/participants/{participantKey:guid}/consent/liveness-fallback",
                IssueCoordinatorLivenessFallbackAsync)
            .RequireGxPCapability("beacon.consent.manage")
            .RequireGxPProductSignature("beacon.consent.liveness_fallback", static http => http.Request.Path.Value ?? string.Empty)
            .Produces<CoordinatorLivenessFallbackIssueReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return staff;
    }

    private static async Task<IResult> IssueCoordinatorLivenessFallbackAsync(
        Guid studyKey,
        Guid participantKey,
        [FromBody] CoordinatorFallbackBody body,
        [FromServices] IBeaconConsentService consentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (caller.IsParticipant)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "BEACON.SCOPE_DENIED",
                detail: "Participant callers cannot issue coordinator liveness fallback tokens.");
        }

        if (body.SiteKey == Guid.Empty)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "BEACON.LIVENESS_FALLBACK_INVALID",
                detail: "A valid non-empty site_key is required for coordinator liveness fallback.");
        }

        if (body.TenantKey.HasValue
            && body.TenantKey.Value != Guid.Empty
            && body.TenantKey.Value != caller.TenantId.Value)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "BEACON.SCOPE_DENIED",
                detail: "Requested tenant_key does not match the authenticated staff tenant.");
        }

        if (!scopeGuard.CanAccessStudy(caller, studyKey.ToString("D"))
            || !scopeGuard.CanAccessSite(caller, body.SiteKey.ToString("D")))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "BEACON.SCOPE_DENIED",
                detail: "Staff caller is not authorized for the requested study or site scope.");
        }

        var request = new CoordinatorLivenessFallbackRequest(
            caller.TenantId,
            new ClinicalStudyId(studyKey),
            new ClinicalSiteId(body.SiteKey),
            new ClinicalParticipantId(participantKey),
            body.Reason);

        CoordinatorLivenessFallbackIssueOutcome outcome = await consentService
            .IssueCoordinatorLivenessFallbackAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);

        return MapIssueResult(outcome);
    }

    private static IResult MapIssueResult(CoordinatorLivenessFallbackIssueOutcome outcome)
    {
        if (outcome.Issued
            && outcome.FallbackId.HasValue
            && outcome.ExpiresAtUtc.HasValue
            && !string.IsNullOrWhiteSpace(outcome.LivenessJti))
        {
            return TypedResults.Ok(new CoordinatorLivenessFallbackIssueReceipt(
                Issued: true,
                FallbackId: outcome.FallbackId.Value,
                LivenessJti: outcome.LivenessJti,
                ExpiresAtUtc: outcome.ExpiresAtUtc.Value,
                Status: outcome.Status));
        }

        int statusCode = outcome.FailureCode switch
        {
            "BEACON.SCOPE_DENIED" or "BEACON.CONSENT_WITHDRAWN" or "BEACON.PARTICIPANT_INELIGIBLE" => StatusCodes.Status403Forbidden,
            "BEACON.PARTICIPANT_NOT_ENROLLED" => StatusCodes.Status404NotFound,
            "BEACON.LIVENESS_UNAVAILABLE" => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status400BadRequest,
        };

        return TypedResults.Problem(
            statusCode: statusCode,
            title: outcome.FailureCode ?? "BEACON.LIVENESS_FAILED",
            detail: outcome.FailureDetail ?? "Coordinator liveness fallback issuance failed.",
            extensions: new Dictionary<string, object?>
            {
                ["issued"] = outcome.Issued,
                ["status"] = outcome.Status,
            });
    }
}
