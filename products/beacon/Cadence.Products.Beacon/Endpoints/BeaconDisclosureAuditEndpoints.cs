using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Audit;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Beacon.Endpoints;

/// <summary>
/// Staff endpoints for consent-governed disclosure decision auditing and masked retrieval
/// under <c>/api/v1/beacon</c> (CORE-FEAT-785, CORE-AMB-731).
/// </summary>
internal static class BeaconDisclosureAuditEndpoints
{
    public sealed record EvaluateConsentDisclosureRequest(
        Guid ParticipantKey,
        Guid? SiteKey,
        string RecipientId,
        string PolicyId,
        string PolicyVersion,
        string PurposeOfUse,
        string ReasonForChange,
        IReadOnlyList<string>? DataCategories = null,
        string? DelegatedClientId = null);

    public sealed record DisclosureAuditResponse(
        IReadOnlyList<ConsentDisclosureAuditRecord> Items);

    internal static void MapBeaconDisclosureAuditRoutes(this RouteGroupBuilder staff)
    {
        staff.MapPost("/studies/{studyKey:guid}/consent-disclosures/evaluate", EvaluateDisclosureAsync)
            .WithName("BeaconEvaluateConsentDisclosure")
            .RequireGxPCapability("beacon.consent.write")
            .Produces<ConsentDisclosureAuditRecord>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        staff.MapGet("/studies/{studyKey:guid}/consent-disclosures/audit", QueryDisclosureAuditAsync)
            .WithName("BeaconQueryConsentDisclosureAudit")
            .RequireGxPCapability("beacon.consent.read")
            .Produces<DisclosureAuditResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    private static async Task<IResult> EvaluateDisclosureAsync(
        Guid studyKey,
        [FromBody] EvaluateConsentDisclosureRequest request,
        [FromServices] BeaconConsentDisclosureEvaluator evaluator,
        [FromServices] IConsentDisclosureAuditService auditService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId) || caller.IsParticipant)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "BEACON.UNAUTHENTICATED",
                detail: "Authenticated clinical staff identity is required.");
        }

        if (studyKey == Guid.Empty || request.ParticipantKey == Guid.Empty)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "BEACON.INVALID_DISCLOSURE_SCOPE",
                detail: "StudyKey and ParticipantKey must be non-empty.");
        }

        if (!scopeGuard.CanAccessStudy(caller, studyKey.ToString("D"))
            || (request.SiteKey is { } requestedSite && requestedSite != Guid.Empty && !scopeGuard.CanAccessSite(caller, requestedSite.ToString("D"))))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "BEACON.SCOPE_DENIED",
                detail: "Caller lacks study or site scope for consent disclosure evaluation.");
        }

        if (string.IsNullOrWhiteSpace(request.RecipientId)
            || string.IsNullOrWhiteSpace(request.PolicyId)
            || string.IsNullOrWhiteSpace(request.PolicyVersion)
            || string.IsNullOrWhiteSpace(request.PurposeOfUse)
            || string.IsNullOrWhiteSpace(request.ReasonForChange))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "BEACON.INVALID_DISCLOSURE_REQUEST",
                detail: "RecipientId, PolicyId, PolicyVersion, PurposeOfUse, and ReasonForChange are required.");
        }

        BeaconConsentDisclosureEvaluation evaluation = await evaluator
            .EvaluateAsync(caller.TenantId, studyKey, request.ParticipantKey, request.SiteKey, cancellationToken)
            .ConfigureAwait(false);

        if (evaluation.HasSiteConflict)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "BEACON.SITE_SCOPE_MISMATCH",
                detail: "Requested SiteKey conflicts with the participant's recorded study site.");
        }

        bool hasAllSiteAccess = HasAllSiteAccess(caller);
        if (evaluation.EffectiveSiteKey is { } effectiveSite)
        {
            if (!scopeGuard.CanAccessSite(caller, effectiveSite.ToString("D")))
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "BEACON.SCOPE_DENIED",
                    detail: "Caller lacks site scope for the participant's recorded site.");
            }
        }
        else if (!hasAllSiteAccess)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "BEACON.SCOPE_DENIED",
                detail: "Participant site could not be determined for site-scoped caller.");
        }

        ConsentDisclosureAuditRecord record = await auditService.RecordDecisionAsync(
            new ConsentDisclosureEvaluationRequest(
                TenantId: caller.TenantId,
                StudyKey: studyKey,
                SiteKey: evaluation.EffectiveSiteKey,
                ParticipantKey: request.ParticipantKey,
                ActorId: caller.ActorId,
                RecipientId: request.RecipientId,
                Outcome: evaluation.Outcome,
                PolicyContext: new ConsentDisclosurePolicyContext(
                    PolicyId: request.PolicyId,
                    PolicyVersion: request.PolicyVersion,
                    PurposeOfUse: request.PurposeOfUse,
                    ConsentDirectiveId: evaluation.ConsentDirectiveId,
                    DataCategories: request.DataCategories,
                    DenialCode: evaluation.DenialCode),
                ReasonForChange: request.ReasonForChange,
                DelegatedClientId: request.DelegatedClientId),
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(record);
    }

    private static async Task<IResult> QueryDisclosureAuditAsync(
        Guid studyKey,
        [FromQuery] Guid? siteKey,
        [FromQuery] Guid? participantKey,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] int? limit,
        [FromServices] IConsentDisclosureAuditService auditService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId) || caller.IsParticipant)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "BEACON.UNAUTHENTICATED",
                detail: "Authenticated clinical staff identity is required.");
        }

        if (from is { } fromUtc && to is { } toUtc && fromUtc > toUtc)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "BEACON.INVALID_TIME_RANGE",
                detail: "Query parameter 'from' must be less than or equal to 'to'.");
        }

        bool hasGovernancePrivilege = HasGovernanceAuditPrivilege(caller);
        if (hasGovernancePrivilege)
        {
            ConsentDisclosureAuditQueryResult governanceResult = await auditService.QueryDecisionsAsync(
                new ConsentDisclosureAuditQuery(
                    TenantId: caller.TenantId,
                    CallerActorId: caller.ActorId,
                    HasGovernanceAuditPrivilege: true,
                    StudyKey: studyKey,
                    SiteKey: siteKey,
                    ParticipantKey: participantKey,
                    FromUtc: from,
                    ToUtc: to,
                    Limit: limit ?? 100,
                    SiteScopeUnrestricted: true),
                cancellationToken).ConfigureAwait(false);

            return TypedResults.Ok(new DisclosureAuditResponse(governanceResult.Items));
        }

        // Zero-leak masking: unauthorized or out-of-scope callers receive an empty list
        // without revealing whether protected disclosure decisions exist.
        if (!scopeGuard.CanAccessStudy(caller, studyKey.ToString("D")))
        {
            return TypedResults.Ok(new DisclosureAuditResponse([]));
        }

        bool hasAllSiteAccess = HasAllSiteAccess(caller);
        HashSet<Guid>? authorizedSites;
        bool siteScopeUnrestricted;

        if (!hasAllSiteAccess)
        {
            HashSet<Guid> callerSiteIds = ParseAssignedSiteIds(caller.AssignedSites);
            if (callerSiteIds.Count == 0
                || (siteKey is { } requestedSite && !callerSiteIds.Contains(requestedSite)))
            {
                return TypedResults.Ok(new DisclosureAuditResponse([]));
            }

            authorizedSites = siteKey is { } sk ? [sk] : callerSiteIds;
            siteScopeUnrestricted = false;
        }
        else
        {
            authorizedSites = siteKey is { } sk ? [sk] : null;
            siteScopeUnrestricted = siteKey is null;
        }

        ConsentDisclosureAuditQueryResult result = await auditService.QueryDecisionsAsync(
            new ConsentDisclosureAuditQuery(
                TenantId: caller.TenantId,
                CallerActorId: caller.ActorId,
                HasGovernanceAuditPrivilege: false,
                StudyKey: studyKey,
                SiteKey: siteKey,
                ParticipantKey: participantKey,
                AuthorizedStudyKeys: new HashSet<Guid> { studyKey },
                AuthorizedSiteKeys: authorizedSites,
                FromUtc: from,
                ToUtc: to,
                Limit: limit ?? 100,
                SiteScopeUnrestricted: siteScopeUnrestricted),
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(new DisclosureAuditResponse(result.Items));
    }

    private static bool HasGovernanceAuditPrivilege(GxPCallerContext caller) =>
        ConsentDisclosureAuditQuery.HasCanonicalGovernanceAuditPrivilege(caller.Roles);

    private static bool HasAllSiteAccess(GxPCallerContext caller) =>
        caller.AssignedSites.Contains("*")
        || (caller.AssignedSites.Count == 0
            && caller.AssignedStudies.Contains("*")
            && !caller.IsParticipant);

    private static HashSet<Guid> ParseAssignedSiteIds(IReadOnlySet<string> assignedSites)
    {
        var ids = new HashSet<Guid>();
        foreach (string raw in assignedSites)
        {
            if (Guid.TryParse(raw.Trim(), out Guid parsed) && parsed != Guid.Empty)
            {
                ids.Add(parsed);
            }
        }

        return ids;
    }
}
