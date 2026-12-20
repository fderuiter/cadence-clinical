using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Concurrency;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;
using Cadence.Products.Atlas.Startup;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
            .RequireGxPProductBoundSignature("atlas.greenlight.certify", ResolveCertifySignatureAction)
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        startup.MapGet("/studies/{studyKey:guid}/sites/{siteKey:guid}/greenlight", GetGreenlightAsync)
            .RequireGxPCapability("atlas.startup.read")
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden);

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

    private static string? ResolveCertifySignatureAction(EndpointFilterInvocationContext context)
    {
        SiteGreenlightRequest? request = context.Arguments.OfType<SiteGreenlightRequest>().FirstOrDefault();
        if (request is null
            || request.StudyKey.IsEmpty
            || request.SiteKey.IsEmpty
            || !TryResolveExpectedReadinessRevision(context.HttpContext.Request, request, out string? expectedRevision, out _))
        {
            return null;
        }

        return BuildGreenlightCertifySignatureAction(request.StudyKey, request.SiteKey, expectedRevision!);
    }

    private static bool TryResolveExpectedReadinessRevision(
        HttpRequest httpRequest,
        SiteGreenlightRequest? request,
        out string? expectedRevision,
        out bool usedIfMatch)
    {
        expectedRevision = null;
        usedIfMatch = false;

        string? bodyRevision = NormalizeRevisionToken(request?.ExpectedReadinessRevision);
        bool hasBodyRevision = !string.IsNullOrWhiteSpace(request?.ExpectedReadinessRevision);
        if (hasBodyRevision && bodyRevision is null)
        {
            return false;
        }

        string rawIfMatch = httpRequest.Headers.IfMatch.ToString().Trim();
        string? headerRevision = null;
        if (!string.IsNullOrEmpty(rawIfMatch))
        {
            usedIfMatch = true;
            headerRevision = ParseStrongSingleIfMatch(rawIfMatch);
            if (headerRevision is null)
            {
                return false;
            }
        }

        if (headerRevision is not null && bodyRevision is not null
            && !string.Equals(headerRevision, bodyRevision, StringComparison.Ordinal))
        {
            return false;
        }

        expectedRevision = headerRevision ?? bodyRevision;
        return !string.IsNullOrWhiteSpace(expectedRevision);
    }

    private static string? ParseStrongSingleIfMatch(string rawHeader)
    {
        if (string.IsNullOrWhiteSpace(rawHeader)
            || rawHeader.Contains(',', StringComparison.Ordinal)
            || rawHeader.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string unquoted = rawHeader.Length >= 2 && rawHeader[0] == '"' && rawHeader[^1] == '"'
            ? rawHeader[1..^1]
            : rawHeader;

        return NormalizeRevisionToken(unquoted);
    }

    private static string? NormalizeRevisionToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        return string.Equals(trimmed, "*", StringComparison.Ordinal) ? null : trimmed;
    }

    private static void WriteReadinessETag(HttpContext httpContext, SiteGreenlightStatus status)
    {
        if (!string.IsNullOrWhiteSpace(status.ReadinessRevision))
        {
            httpContext.Response.Headers.ETag = $"\"{status.ReadinessRevision}\"";
        }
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
        WriteReadinessETag(httpContext, status);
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

        if (!TryResolveExpectedReadinessRevision(httpContext.Request, request, out string? expectedRevision, out bool usedIfMatch))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.EXPECTED_READINESS_REVISION_REQUIRED",
                detail: "A valid expected readiness revision (expected_readiness_revision or strong If-Match header) is required for greenlight certification.");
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

        SiteGreenlightRequest effectiveRequest = request with
        {
            ReasonForChange = changeReason,
            ExpectedReadinessRevision = expectedRevision,
        };

        SiteGreenlightStatus status;
        try
        {
            status = await startupService
                .CertifyGreenlightAsync(caller, effectiveRequest, verifiedSigner, signatureReceiptId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AtlasGreenlightRevisionConflictException ex)
        {
            return StaleGreenlightRevisionProblem(usedIfMatch, ex.ExpectedRevision, ex.CurrentRevision, ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StaleGreenlightRevisionProblem(
                usedIfMatch,
                expectedRevision!,
                currentRevision: null,
                "Site greenlight readiness changed concurrently before certification committed. Reload the current readiness state, review it, and obtain a fresh signature.");
        }

        if (!status.IsGreenlit)
        {
            WriteReadinessETag(httpContext, status);
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "ATLAS.GREENLIGHT_FACETS_UNFULFILLED",
                detail: "Site greenlight certification failed because one or more of the six required facets are unfulfilled.",
                extensions: new Dictionary<string, object?>
                {
                    ["completed_facet_count"] = status.CompletedFacetCount,
                    ["status"] = status.Status,
                    ["readiness_revision"] = status.ReadinessRevision,
                    ["unfulfilled_facets"] = status.UnfulfilledFacets ?? [],
                });
        }

        WriteReadinessETag(httpContext, status);
        return TypedResults.Ok(status);
    }

    private static IResult StaleGreenlightRevisionProblem(
        bool usedIfMatch,
        string expectedRevision,
        string? currentRevision,
        string detail) =>
        TypedResults.Problem(
            statusCode: usedIfMatch ? StatusCodes.Status412PreconditionFailed : StatusCodes.Status409Conflict,
            title: "ATLAS.STALE_GREENLIGHT_REVISION",
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = StandaloneConcurrencyExceptionHandler.ConflictCode,
                ["expected_readiness_revision"] = expectedRevision,
                ["current_readiness_revision"] = currentRevision,
            });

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
        if (status is null)
        {
            return TypedResults.NotFound();
        }

        WriteReadinessETag(httpContext, status);
        return TypedResults.Ok(status);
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
