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
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Atlas.Endpoints;

/// <summary>
/// Minimal API route registrations for Cadence Atlas under <c>/api/v1/atlas</c>, guarded by
/// <c>RequireAuthorization()</c>, <c>RequireGxPCapability(...)</c>, and explicit blinding denial of <c>allocate.*</c>.
/// </summary>
public static class AtlasEndpoints
{
    public sealed record FileMonitoringReportRequest(IReadOnlyList<string> Findings, string ReasonForChange);

    public sealed record FileEssentialDocumentBody(
        Guid StudyKey,
        Guid SiteKey,
        string TmfZoneCode,
        string Title,
        string FileName,
        string ContentType,
        string ContentBase64,
        string ReasonForChange);

    /// <summary>
    /// Maps all Cadence Atlas endpoints under <c>/api/v1/atlas</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapAtlasEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder atlas = endpoints.MapGroup("/api/v1/atlas")
            .WithTags("Cadence Atlas")
            .AddEndpointFilter(new AtlasAllocateBlindingDenialFilter());

        RouteGroupBuilder startup = atlas.MapGroup("/startup");
        startup.MapPost("/greenlight", EvaluateGreenlightAsync)
            .RequireGxPCapability("atlas.startup.write")
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        startup.MapGet("/studies/{studyKey:guid}/sites/{siteKey:guid}/greenlight", GetGreenlightAsync)
            .RequireGxPCapability("atlas.startup.read")
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        RouteGroupBuilder delegation = atlas.MapGroup("/delegation");
        delegation.MapPost("/grant", GrantDelegationAsync)
            .RequireGxPCapability("atlas.delegation.manage")
            .Produces<DoaPropagationReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        delegation.MapPost("/revoke", RevokeDelegationAsync)
            .RequireGxPCapability("atlas.delegation.manage")
            .Produces<DoaPropagationReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        delegation.MapGet("/studies/{studyKey:guid}/sites/{siteKey:guid}", ListDelegationsAsync)
            .RequireGxPCapability("atlas.delegation.read")
            .Produces<IReadOnlyList<DoaPropagationReceipt>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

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

        RouteGroupBuilder documents = atlas.MapGroup("/documents");
        documents.MapPost("/", FileDocumentAsync)
            .RequireGxPCapability("atlas.documents.write")
            .Produces<EssentialDocumentDescriptor>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        documents.MapGet("/{documentId:guid}", RetrieveDocumentAsync)
            .RequireGxPCapability("atlas.documents.read")
            .Produces<EssentialDocumentDescriptor>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        documents.MapGet("/studies/{studyKey:guid}", ListDocumentsAsync)
            .RequireGxPCapability("atlas.documents.read")
            .Produces<IReadOnlyList<EssentialDocumentDescriptor>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        atlas.MapSiteComplianceRoutes();

        return endpoints;
    }

    private static async Task<IResult> EvaluateGreenlightAsync(
        [FromBody] SiteGreenlightRequest request,
        [FromServices] IAtlasSiteStartupService startupService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        SiteGreenlightStatus status = await startupService
            .EvaluateGreenlightAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(status);
    }

    private static async Task<IResult> GetGreenlightAsync(
        Guid studyKey,
        Guid siteKey,
        [FromServices] IAtlasSiteStartupService startupService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        SiteGreenlightStatus? status = await startupService
            .GetGreenlightStatusAsync(caller.TenantId, new ClinicalStudyId(studyKey), new ClinicalSiteId(siteKey), cancellationToken)
            .ConfigureAwait(false);
        return status is null ? TypedResults.NotFound() : TypedResults.Ok(status);
    }

    private static async Task<IResult> GrantDelegationAsync(
        [FromBody] DoaAssignmentRequest request,
        [FromServices] IAtlasDelegationService delegationService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (AtlasDelegationService.IsForbiddenAllocateCapability(request.Capability))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.ALLOCATE_BLINDING_DENIED",
                detail: $"Atlas roles cannot grant or access blinding-protected capability '{request.Capability}'.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        DoaPropagationReceipt receipt = await delegationService
            .GrantDelegationAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(receipt);
    }

    private static async Task<IResult> RevokeDelegationAsync(
        [FromBody] DoaRevocationRequest request,
        [FromServices] IAtlasDelegationService delegationService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (AtlasDelegationService.IsForbiddenAllocateCapability(request.Capability))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.ALLOCATE_BLINDING_DENIED",
                detail: $"Atlas roles cannot revoke or access blinding-protected capability '{request.Capability}'.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        DoaPropagationReceipt receipt = await delegationService
            .RevokeDelegationAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(receipt);
    }

    private static async Task<IResult> ListDelegationsAsync(
        Guid studyKey,
        Guid siteKey,
        [FromServices] IAtlasDelegationService delegationService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<DoaPropagationReceipt> list = await delegationService
            .ListDelegationsAsync(caller.TenantId, new ClinicalStudyId(studyKey), new ClinicalSiteId(siteKey), cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(list);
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

    private static async Task<IResult> FileDocumentAsync(
        [FromBody] FileEssentialDocumentBody body,
        [FromServices] IAtlasDocumentService documentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        byte[] contentBytes;
        try
        {
            contentBytes = Convert.FromBase64String(body.ContentBase64);
        }
        catch (FormatException)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.INVALID_DOCUMENT_PAYLOAD",
                detail: "Document content must be valid base64.");
        }

        var filingRequest = new EssentialDocumentFilingRequest(
            caller.TenantId,
            new ClinicalStudyId(body.StudyKey),
            new ClinicalSiteId(body.SiteKey),
            body.TmfZoneCode,
            body.Title,
            body.FileName,
            body.ContentType,
            contentBytes,
            body.ReasonForChange);

        EssentialDocumentDescriptor descriptor = await documentService
            .FileDocumentAsync(caller, filingRequest, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Created($"/api/v1/atlas/documents/{descriptor.DocumentId:D}", descriptor);
    }

    private static async Task<IResult> RetrieveDocumentAsync(
        Guid documentId,
        [FromServices] IAtlasDocumentService documentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        (EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)? result = await documentService
            .RetrieveDocumentAsync(caller.TenantId, documentId, cancellationToken)
            .ConfigureAwait(false);
        return result is null ? TypedResults.NotFound() : TypedResults.Ok(result.Value.Descriptor);
    }

    private static async Task<IResult> ListDocumentsAsync(
        Guid studyKey,
        Guid? siteKey,
        [FromServices] IAtlasDocumentService documentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<EssentialDocumentDescriptor> docs = await documentService
            .ListDocumentsAsync(
                caller.TenantId,
                new ClinicalStudyId(studyKey),
                siteKey.HasValue ? new ClinicalSiteId(siteKey.Value) : null,
                cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(docs);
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
