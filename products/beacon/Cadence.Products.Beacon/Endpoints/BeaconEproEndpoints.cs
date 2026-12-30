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

namespace Cadence.Products.Beacon.Endpoints;

/// <summary>
/// Minimal API route registrations for durable ePRO submission ingestion and staff triage views.
/// </summary>
internal static class BeaconEproEndpoints
{
    public static void MapBeaconStaffEproRoutes(this RouteGroupBuilder staffStudies)
    {
        staffStudies.MapGet("/epro/submissions", ListStaffSubmissionsAsync)
            .RequireGxPCapability("beacon.epro.read")
            .Produces<IReadOnlyList<BeaconEproSubmissionSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        staffStudies.MapGet("/epro/quarantined", ListStaffQuarantinedAsync)
            .RequireGxPCapability("beacon.epro.read")
            .Produces<IReadOnlyList<BeaconEproQuarantineSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        staffStudies.MapGet("/epro/defeated", ListStaffDefeatedAsync)
            .RequireGxPCapability("beacon.epro.read")
            .Produces<IReadOnlyList<BeaconEproDefeatedSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    public static void MapBeaconParticipantEproRoutes(this RouteGroupBuilder participant)
    {
        participant.MapPost("/studies/{studyKey:guid}/epro/submissions", SubmitParticipantEproAsync)
            .Produces<BeaconEproIngestionResult>(StatusCodes.Status200OK)
            .Produces<BeaconEproIngestionResult>(StatusCodes.Status201Created)
            .Produces<BeaconEproIngestionResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        participant.MapGet("/studies/{studyKey:guid}/epro/submissions", ListParticipantEproAsync)
            .Produces<IReadOnlyList<BeaconEproSubmissionSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> ListStaffSubmissionsAsync(
        Guid studyKey,
        Guid participantKey,
        int? limit,
        string? cursor,
        [FromServices] IBeaconEproIngestionService eproService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(cursor) && !BeaconCursorCodec.TryDecode(cursor, out _, out _))
        {
            return BeaconCursorCodec.InvalidCursorProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        BeaconPage<BeaconEproSubmissionSummary> page = await eproService
            .ListSubmissionsPageAsync(
                caller.TenantId,
                new ClinicalStudyId(studyKey),
                new ClinicalParticipantId(participantKey),
                limit,
                cursor,
                cancellationToken)
            .ConfigureAwait(false);
        BeaconCursorCodec.ApplyPaginationHeaders(httpContext.Response, page.NextCursor, page.HasMore);
        return TypedResults.Ok(page.Items);
    }

    private static async Task<IResult> ListStaffQuarantinedAsync(
        Guid studyKey,
        Guid? participantKey,
        int? limit,
        string? cursor,
        [FromServices] IBeaconEproIngestionService eproService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(cursor) && !BeaconCursorCodec.TryDecode(cursor, out _, out _))
        {
            return BeaconCursorCodec.InvalidCursorProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        ClinicalParticipantId? pid = participantKey.HasValue ? new ClinicalParticipantId(participantKey.Value) : null;
        BeaconPage<BeaconEproQuarantineSummary> page = await eproService
            .ListQuarantinedPageAsync(
                caller.TenantId,
                new ClinicalStudyId(studyKey),
                pid,
                caller,
                limit,
                cursor,
                cancellationToken)
            .ConfigureAwait(false);
        BeaconCursorCodec.ApplyPaginationHeaders(httpContext.Response, page.NextCursor, page.HasMore);
        return TypedResults.Ok(page.Items);
    }

    private static async Task<IResult> ListStaffDefeatedAsync(
        Guid studyKey,
        Guid? participantKey,
        int? limit,
        string? cursor,
        [FromServices] IBeaconEproIngestionService eproService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(cursor) && !BeaconCursorCodec.TryDecode(cursor, out _, out _))
        {
            return BeaconCursorCodec.InvalidCursorProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        ClinicalParticipantId? pid = participantKey.HasValue ? new ClinicalParticipantId(participantKey.Value) : null;
        BeaconPage<BeaconEproDefeatedSummary> page = await eproService
            .ListDefeatedPageAsync(
                caller.TenantId,
                new ClinicalStudyId(studyKey),
                pid,
                caller,
                limit,
                cursor,
                cancellationToken)
            .ConfigureAwait(false);
        BeaconCursorCodec.ApplyPaginationHeaders(httpContext.Response, page.NextCursor, page.HasMore);
        return TypedResults.Ok(page.Items);
    }

    private static async Task<IResult> SubmitParticipantEproAsync(
        Guid studyKey,
        [FromBody] BeaconEproSubmissionRequest request,
        [FromServices] IBeaconEproIngestionService eproService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        BeaconEproIngestionResult result = await eproService
            .IngestSubmissionAsync(caller, caller.TenantId, new ClinicalStudyId(studyKey), request, cancellationToken)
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

    private static async Task<IResult> ListParticipantEproAsync(
        Guid studyKey,
        int? limit,
        string? cursor,
        [FromServices] IBeaconEproIngestionService eproService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(cursor) && !BeaconCursorCodec.TryDecode(cursor, out _, out _))
        {
            return BeaconCursorCodec.InvalidCursorProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!Guid.TryParse(caller.ParticipantSubject, out Guid parsed) || parsed == Guid.Empty)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden", detail: "Invalid participant subject scope.");
        }

        BeaconPage<BeaconEproSubmissionSummary> page = await eproService
            .ListSubmissionsPageAsync(
                caller.TenantId,
                new ClinicalStudyId(studyKey),
                new ClinicalParticipantId(parsed),
                limit,
                cursor,
                cancellationToken)
            .ConfigureAwait(false);
        BeaconCursorCodec.ApplyPaginationHeaders(httpContext.Response, page.NextCursor, page.HasMore);
        return TypedResults.Ok(page.Items);
    }
}
