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

        RouteGroupBuilder startup = atlas.MapGroup("/startup");
        startup.MapPost("/greenlight", EvaluateGreenlightAsync)
            .WithName("AtlasEvaluateSiteGreenlight")
            .RequireGxPCapability("atlas.startup.write")
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        startup.MapPost("/greenlight/certify", CertifyGreenlightAsync)
            .WithName("AtlasCertifySiteGreenlight")
            .RequireGxPCapability("atlas.startup.write")
            .RequireGxPProductSignature("atlas.greenlight.certify", static http => http.Request.Path.Value ?? "/api/v1/atlas/startup/greenlight/certify")
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        startup.MapGet("/studies/{studyKey:guid}/sites/{siteKey:guid}/greenlight", GetGreenlightAsync)
            .RequireGxPCapability("atlas.startup.read")
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        RouteGroupBuilder delegation = atlas.MapGroup("/delegation");
        delegation.MapPost("/grant", GrantDelegationAsync)
            .RequireGxPCapability("atlas.delegation.manage")
            .RequireGxPProductSignature("atlas.delegation.grant", static http => http.Request.Path.Value ?? "/api/v1/atlas/delegation/grant")
            .Produces<DoaPropagationReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        delegation.MapPost("/revoke", RevokeDelegationAsync)
            .RequireGxPCapability("atlas.delegation.manage")
            .RequireGxPProductSignature("atlas.delegation.revoke", static http => http.Request.Path.Value ?? "/api/v1/atlas/delegation/revoke")
            .Produces<DoaPropagationReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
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

        documents.MapGet("/studies/{studyKey:guid}/completeness", GetDocumentCompletenessAsync)
            .WithName("AtlasGetDocumentCompleteness")
            .RequireGxPCapability("atlas.documents.read")
            .Produces<AtlasFilingCompletenessReport>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        documents.MapGet("/{documentId:guid}/signature-evidence", GetDocumentSignatureEvidenceAsync)
            .WithName("AtlasGetDocumentSignatureEvidence")
            .RequireGxPCapability("atlas.documents.read")
            .Produces<EssentialDocumentSignatureEvidence>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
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

    private static async Task<IResult> CertifyGreenlightAsync(
        [FromBody] SiteGreenlightRequest request,
        [FromServices] IAtlasSiteStartupService startupService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? changeReason = SiteComplianceEndpoints.ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(changeReason))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.CHANGE_REASON_REQUIRED",
                detail: "The X-Change-Reason header is required for 21 CFR Part 11 audit compliance.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureReceiptId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(signatureReceiptId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "A verified single-use 21 CFR Part 11 X-Sig-Token is required for greenlight certification.");
        }

        SiteGreenlightRequest effectiveRequest = request with { ReasonForChange = changeReason };
        SiteGreenlightStatus status = await startupService
            .CertifyGreenlightAsync(caller, effectiveRequest, verifiedSigner, signatureReceiptId, cancellationToken)
            .ConfigureAwait(false);

        if (!status.IsGreenlit)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "ATLAS.GREENLIGHT_FACETS_UNFULFILLED",
                detail: "Site greenlight certification failed because one or more of the six required facets are unfulfilled.",
                extensions: new Dictionary<string, object?>
                {
                    ["completed_facet_count"] = status.CompletedFacetCount,
                    ["status"] = status.Status,
                    ["unfulfilled_facets"] = status.UnfulfilledFacets ?? [],
                });
        }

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
        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(signatureTokenId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "A verified single-use 21 CFR Part 11 X-Sig-Token is required for Delegation of Authority grant.");
        }

        DoaAssignmentRequest verifiedRequest = request with
        {
            SignerDisplayName = verifiedSigner,
            SignatureTokenId = signatureTokenId,
        };
        DoaPropagationReceipt receipt = await delegationService
            .GrantDelegationAsync(caller, verifiedRequest, cancellationToken)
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
        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(signatureTokenId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "A verified single-use 21 CFR Part 11 X-Sig-Token is required for Delegation of Authority revocation.");
        }

        DoaRevocationRequest verifiedRequest = request with
        {
            SignerDisplayName = verifiedSigner,
            SignatureTokenId = signatureTokenId,
        };
        DoaPropagationReceipt receipt = await delegationService
            .RevokeDelegationAsync(caller, verifiedRequest, cancellationToken)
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
            body.ReasonForChange,
            body.Status,
            body.Signer,
            body.SignedAtUtc,
            body.SignatureReceiptId,
            body.SignatureManifestation);

        try
        {
            EssentialDocumentDescriptor descriptor = await documentService
                .FileDocumentAsync(caller, filingRequest, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Created($"/api/v1/atlas/documents/{descriptor.DocumentId:D}", descriptor);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.INVALID_TMF_TAXONOMY",
                detail: ex.Message);
        }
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

    private static async Task<IResult> GetDocumentCompletenessAsync(
        Guid studyKey,
        [FromQuery] Guid? siteKey,
        [FromQuery] string? expectedArtifactCodes,
        [FromQuery] DateTimeOffset? cutoffUtc,
        [FromServices] IAtlasDocumentService documentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        string[] expected = string.IsNullOrWhiteSpace(expectedArtifactCodes)
            ? []
            : expectedArtifactCodes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        try
        {
            AtlasFilingCompletenessReport report = await documentService
                .EvaluateCompletenessAsync(
                    caller.TenantId,
                    new ClinicalStudyId(studyKey),
                    siteKey.HasValue ? new ClinicalSiteId(siteKey.Value) : null,
                    expected,
                    cutoffUtc,
                    cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(report);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.INVALID_TMF_TAXONOMY",
                detail: ex.Message);
        }
    }

    private static async Task<IResult> GetDocumentSignatureEvidenceAsync(
        Guid documentId,
        [FromServices] IAtlasDocumentService documentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        EssentialDocumentSignatureEvidence? evidence = await documentService
            .GetVersionSignatureEvidenceAsync(caller.TenantId, documentId, cancellationToken)
            .ConfigureAwait(false);
        return evidence is null ? TypedResults.NotFound() : TypedResults.Ok(evidence);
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
