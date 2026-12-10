using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Application;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Apps.Etmf.Endpoints;

public static class EtmfDocumentEndpoints
{
    public static void MapEtmfDocumentEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/v1/etmf")
            .WithTags("EtmfIntelligenceEndpoints");

        group.MapGet("/documents", GetDocuments)
            .Produces<List<TmfDocumentSummaryDto>>(StatusCodes.Status200OK)
            .RequireDynamicCapability("etmf_document:read")
            .RequireCallerStudyAndSiteScope();
        group.MapGet("/documents/{document_id}", GetDocumentById)
            .Produces<TmfDocumentDetailDto>(StatusCodes.Status200OK)
            .RequireDynamicCapability("etmf_document:read")
            .RequireCallerStudyAndSiteScope();
        group.MapGet("/documents/{document_id}/content", DownloadDocumentContent).RequireDynamicCapability("etmf_document:read").RequireCallerStudyAndSiteScope();
        group.MapPost("/documents/{document_id}/submit-qc", SubmitDocumentForQc).RequireDynamicCapability("etmf_document:create").RequireCallerStudyAndSiteScope();
        group.MapPatch("/documents/{document_id}/taxonomy", UpdateDocumentTaxonomy).RequireDynamicCapability("etmf_document:tag").RequireCallerStudyAndSiteScope();
        group.MapPost("/documents/{document_id}/sign-off", SignDocument)
            .Produces<TmfDocumentDetailDto>(StatusCodes.Status200OK)
            .RequireDynamicCapability("etmf_document:transition_clinical_qc")
            .RequireCallerStudyAndSiteScope()
            .RequireElectronicSignature("etmf.document.sign_off", static http => http.Request.Path.Value ?? string.Empty);

        group.MapGet("/completeness", GetCompleteness)
            .Produces<EtmfCompletenessResponse>(StatusCodes.Status200OK)
            .RequireDynamicCapability("etmf_document:read")
            .RequireCallerStudyAndSiteScope();

        group.MapPost("/ingest", IngestDocument).RequireDynamicCapability("etmf_document:create").RequireCallerStudyAndSiteScope();
        group.MapGet("/taxonomy", GetTaxonomy).RequireDynamicCapability("etmf_taxonomy:read").RequireCallerStudyScope();
    }

    public static Task<IResult> GetDocuments(
        [FromQuery] string? study_id,
        [FromQuery] int? zone,
        [FromServices] IEtmfDocumentService documentService,
        HttpContext httpContext,
        CancellationToken ct,
        [FromQuery] string? site_id = null,
        [FromQuery] string? artifact_code = null,
        [FromQuery] string? section = null) =>
        documentService.GetDocumentsAsync(study_id, zone, site_id, httpContext, ct, artifact_code, section);

    public static Task<IResult> GetDocumentById(
        [FromRoute] string document_id,
        [FromServices] IEtmfDocumentService documentService,
        HttpContext httpContext,
        CancellationToken ct) =>
        documentService.GetDocumentByIdAsync(document_id, httpContext, ct);

    public static Task<IResult> DownloadDocumentContent(
        [FromRoute] string document_id,
        [FromServices] IEtmfDocumentService documentService,
        HttpContext httpContext,
        CancellationToken ct) =>
        documentService.DownloadDocumentContentAsync(document_id, httpContext, ct);

    public static Task<IResult> SubmitDocumentForQc(
        [FromRoute] string document_id,
        [FromBody] SubmitDocumentForQcRequest request,
        [FromServices] IEtmfDocumentService documentService,
        HttpContext httpContext,
        CancellationToken ct) =>
        documentService.SubmitDocumentForQcAsync(document_id, request, httpContext, ct);

    public static Task<IResult> UpdateDocumentTaxonomy(
        [FromRoute] string document_id,
        [FromBody] UpdateDocumentTaxonomyRequest request,
        [FromServices] IEtmfDocumentService documentService,
        HttpContext httpContext,
        CancellationToken ct) =>
        documentService.UpdateDocumentTaxonomyAsync(document_id, request, httpContext, ct);

    public static Task<IResult> SignDocument(
        [FromRoute] string document_id,
        [FromBody] SignDocumentRequest request,
        [FromServices] IEtmfDocumentService documentService,
        HttpContext httpContext,
        CancellationToken ct) =>
        documentService.SignDocumentAsync(document_id, request, httpContext, ct);

    public static Task<IResult> GetCompleteness(
        [FromQuery] string? study_id,
        [FromQuery] string? milestone,
        [FromQuery] string? site_id,
        [FromServices] IEtmfDocumentService documentService,
        HttpContext httpContext,
        CancellationToken ct) =>
        documentService.GetCompletenessAsync(study_id, milestone, site_id, httpContext, ct);

    public static Task<IResult> IngestDocument(
        [FromBody] IngestDocumentRequest request,
        [FromServices] IEtmfDocumentService documentService,
        HttpContext httpContext,
        CancellationToken ct) =>
        documentService.IngestDocumentAsync(request, httpContext, ct);

    public static Task<IResult> GetTaxonomy([FromQuery] string? version) =>
        Task.FromResult<IResult>(TypedResults.Ok(EtmfClassificationEngine.GetStandardTaxonomy()));
}
