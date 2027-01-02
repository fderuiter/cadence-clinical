using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Atlas.Endpoints;

/// <summary>
/// Minimal API route registrations for Cadence Atlas under <c>/api/v1/atlas</c>, guarded by
/// <c>RequireAuthorization()</c>, <c>RequireGxPCapability(...)</c>, and explicit blinding denial of <c>allocate.*</c>.
/// </summary>
public static class AtlasEndpoints
{
    /// <summary>
    /// Builds the canonical composite target action string for 21 CFR Part 11 <c>X-Sig-Token</c> binding
    /// on site greenlight certification, cryptographically binding the signer's attestation to the reviewed
    /// study, site, and readiness revision.
    /// </summary>
    public static string BuildGreenlightCertifySignatureAction(
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        string expectedReadinessRevision) =>
        $"atlas.greenlight.certify:{studyKey.Value:D}:{siteKey.Value:D}:{expectedReadinessRevision.Trim()}";

    public sealed record FileMonitoringReportRequest(IReadOnlyList<string> Findings, string ReasonForChange);

    public sealed record FileEssentialDocumentBody(
        Guid StudyKey,
        Guid SiteKey,
        string TmfZoneCode,
        string Title,
        string FileName,
        string ContentType,
        string ContentBase64,
        string ReasonForChange,
        string? Status = null,
        string? Signer = null,
        DateTimeOffset? SignedAtUtc = null,
        string? SignatureReceiptId = null,
        string? SignatureManifestation = null);

    /// <summary>
    /// Maps all Cadence Atlas endpoints under <c>/api/v1/atlas</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapAtlasEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder atlas = endpoints.MapGroup("/api/v1/atlas")
            .WithTags("Cadence Atlas")
            .AddEndpointFilter(new AtlasAllocateBlindingDenialFilter());

        atlas.MapAtlasStartupRoutes();
        atlas.MapAtlasDelegationRoutes();

        RouteGroupBuilder monitoring = atlas.MapGroup("/monitoring");
        monitoring.MapPost("/visits", ScheduleVisitAsync)
            .RequireGxPCapability("atlas.monitoring.write")
            .Produces<MonitoringVisitSummary>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        monitoring.MapPost("/visits/{visitId:guid}/report", FileVisitReportAsync)
            .RequireGxPCapability("atlas.monitoring.write")
            .Produces<MonitoringVisitSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        monitoring.MapGet("/studies/{studyKey:guid}/visits", ListVisitsAsync)
            .RequireGxPCapability("atlas.monitoring.read")
            .Produces<IReadOnlyList<MonitoringVisitSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        atlas.MapAtlasDocumentRoutes();
        atlas.MapSiteComplianceRoutes();

        return endpoints;
    }

    private static async Task<IResult> ScheduleVisitAsync(
        [FromBody] MonitoringVisitRequest request,
        [FromServices] IAtlasMonitoringService monitoringService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        MonitoringVisitSummary summary = await monitoringService
            .ScheduleVisitAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Created($"/api/v1/atlas/monitoring/visits/{summary.VisitId:D}", summary);
    }

    private static async Task<IResult> FileVisitReportAsync(
        Guid visitId,
        [FromBody] FileMonitoringReportRequest request,
        [FromServices] IAtlasMonitoringService monitoringService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        try
        {
            MonitoringVisitSummary summary = await monitoringService
                .FileVisitReportAsync(caller, caller.TenantId, visitId, request.Findings, request.ReasonForChange, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(summary);
        }
        catch (KeyNotFoundException)
        {
            return TypedResults.NotFound();
        }
    }

    private static async Task<IResult> ListVisitsAsync(
        Guid studyKey,
        Guid? siteKey,
        [FromServices] IAtlasMonitoringService monitoringService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<MonitoringVisitSummary> visits = await monitoringService
            .ListVisitsAsync(
                caller.TenantId,
                new ClinicalStudyId(studyKey),
                siteKey.HasValue ? new ClinicalSiteId(siteKey.Value) : null,
                cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(visits);
    }

    private sealed class AtlasAllocateBlindingDenialFilter : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            string? requestedCapability = context.HttpContext.Request.Query["capability"].ToString();
            if (AtlasDelegationService.IsForbiddenAllocateCapability(requestedCapability))
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "ATLAS.ALLOCATE_BLINDING_DENIED",
                    detail: "Atlas runtime endpoints deny any allocate.* or treatment-arm capability access.");
            }

            return await next(context).ConfigureAwait(false);
        }
    }
}
