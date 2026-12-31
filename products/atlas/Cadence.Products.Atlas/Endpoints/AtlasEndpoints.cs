using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;
using Cadence.Products.Atlas.Monitoring;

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

    /// <summary>
    /// Builds the canonical composite target action string for 21 CFR Part 11 <c>X-Sig-Token</c> binding
    /// on monitoring visit report filing, cryptographically binding the signer's attestation to the target
    /// visit and optional version index.
    /// </summary>
    public static string BuildMonitoringReportSignatureAction(
        Guid visitId,
        long? expectedVersionIndex = null) =>
        expectedVersionIndex is { } version and > 0
            ? $"atlas.monitoring.report.file:{visitId:D}:v{version}"
            : $"atlas.monitoring.report.file:{visitId:D}";

    public sealed record FileMonitoringReportRequest(
        IReadOnlyList<string> Findings,
        string ReasonForChange,
        long? ExpectedVersionIndex = null);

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
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status423Locked);

        monitoring.MapPost("/visits/{visitId:guid}/report", FileVisitReportAsync)
            .RequireGxPCapability("atlas.monitoring.write")
            .RequireGxPRecordScope(new AtlasMonitoringVisitScopeFilter("atlas.monitoring.write"))
            .RequireGxPProductBoundSignature("atlas.monitoring.report.file", ResolveMonitoringReportSignatureAction)
            .Produces<MonitoringVisitSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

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

    private static string? ResolveMonitoringReportSignatureAction(EndpointFilterInvocationContext context)
    {
        if (!Guid.TryParse(context.HttpContext.GetRouteValue("visitId")?.ToString(), out Guid visitId)
            || visitId == Guid.Empty)
        {
            return null;
        }

        FileMonitoringReportRequest? request = context.Arguments.OfType<FileMonitoringReportRequest>().FirstOrDefault();
        return BuildMonitoringReportSignatureAction(visitId, request?.ExpectedVersionIndex);
    }

    private static async Task<IResult> ScheduleVisitAsync(
        [FromBody] MonitoringVisitRequest request,
        [FromServices] IAtlasMonitoringService monitoringService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!scopeGuard.CanAccessStudy(caller, request.StudyKey.Value.ToString("D"))
            || !scopeGuard.CanAccessSite(caller, request.SiteKey.Value.ToString("D")))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: "Caller does not hold scope for the target study or site.");
        }

        try
        {
            MonitoringVisitSummary summary = await monitoringService
                .ScheduleVisitAsync(caller, request, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Created($"/api/v1/atlas/monitoring/visits/{summary.VisitId:D}", summary);
        }
        catch (AtlasClinicalScopeLockedException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: "ATLAS.CLINICAL_SCOPE_LOCKED",
                detail: ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: ex.Message);
        }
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
        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureReceiptId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(signatureReceiptId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "A verified single-use 21 CFR Part 11 X-Sig-Token is required to file a monitoring visit report.");
        }

        try
        {
            MonitoringVisitSummary summary = await monitoringService
                .FileVisitReportAsync(
                    caller,
                    caller.TenantId,
                    visitId,
                    request.Findings,
                    request.ReasonForChange,
                    verifiedSigner,
                    signatureReceiptId,
                    request.ExpectedVersionIndex,
                    cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(summary);
        }
        catch (AtlasClinicalScopeLockedException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: "ATLAS.CLINICAL_SCOPE_LOCKED",
                detail: ex.Message);
        }
        catch (AtlasMonitoringReportAlreadyFiledException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "ATLAS.MONITORING_REPORT_ALREADY_FILED",
                detail: ex.Message);
        }
        catch (AtlasMonitoringVisitVersionConflictException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "ATLAS.MONITORING_VISIT_VERSION_CONFLICT",
                detail: ex.Message);
        }
        catch (KeyNotFoundException)
        {
            return TypedResults.NotFound();
        }
        catch (UnauthorizedAccessException)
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
        if (!scopeGuard.CanAccessStudy(caller, studyKey.ToString("D"))
            || (siteKey.HasValue && !scopeGuard.CanAccessSite(caller, siteKey.Value.ToString("D"))))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: "Caller does not hold scope for the target study or site.");
        }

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
