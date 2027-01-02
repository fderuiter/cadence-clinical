using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Documents;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Cadence.Products.Atlas.Endpoints;

/// <summary>
/// Minimal API routes for Atlas essential clinical documents (<c>/api/v1/atlas/documents</c>)
/// supporting durable RLS-protected binary storage, verified content download, and single-use
/// 21 CFR Part 11 e-signature sign-off.
/// </summary>
internal static class AtlasDocumentEndpoints
{
    internal static void MapAtlasDocumentRoutes(this RouteGroupBuilder atlas)
    {
        RouteGroupBuilder documents = atlas.MapGroup("/documents");
        documents.MapPost("/", FileDocumentAsync)
            .RequireGxPCapability("atlas.documents.write")
            .Produces<EssentialDocumentDescriptor>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        documents.MapGet("/{documentId:guid}", RetrieveDocumentAsync)
            .RequireGxPCapability("atlas.documents.read")
            .Produces<EssentialDocumentDescriptor>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        documents.MapGet("/{documentId:guid}/content", DownloadDocumentContentAsync)
            .WithName("AtlasDownloadDocumentContent")
            .RequireGxPCapability("atlas.documents.read")
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        documents.MapPost("/{documentId:guid}/sign-off", SignOffDocumentAsync)
            .WithName("AtlasSignOffDocument")
            .RequireGxPCapability("atlas.documents.sign_off")
            .RequireGxPProductSignature("atlas.documents.sign_off", static http => http.Request.Path.Value ?? "/api/v1/atlas/documents/sign-off")
            .Produces<EssentialDocumentDescriptor>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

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
    }

    private static async Task<IResult> FileDocumentAsync(
        [FromBody] AtlasEndpoints.FileEssentialDocumentBody body,
        [FromServices] IAtlasDocumentService documentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        [FromServices] IConfiguration configuration,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        long maxPayloadBytes = AtlasDocumentService.ResolveMaxPayloadBytes(configuration);
        long maxBase64Chars = ((maxPayloadBytes + 2) / 3) * 4;
        if (!string.IsNullOrEmpty(body.ContentBase64) && body.ContentBase64.Length > maxBase64Chars + 4)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "ATLAS.DOCUMENT_PAYLOAD_TOO_LARGE",
                detail: $"Essential document payload exceeds the maximum allowed size of {maxPayloadBytes} bytes.");
        }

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
        catch (AtlasClientSignatureAssertionException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.CLIENT_SIGNATURE_ASSERTION_FORBIDDEN",
                detail: ex.Message);
        }
        catch (AtlasDocumentPayloadTooLargeException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "ATLAS.DOCUMENT_PAYLOAD_TOO_LARGE",
                detail: ex.Message);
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
        EssentialDocumentDescriptor? descriptor = await documentService
            .RetrieveDocumentMetadataAsync(caller.TenantId, documentId, cancellationToken)
            .ConfigureAwait(false);
        return descriptor is null ? TypedResults.NotFound() : TypedResults.Ok(descriptor);
    }

    private static async Task<IResult> DownloadDocumentContentAsync(
        Guid documentId,
        [FromServices] IAtlasDocumentService documentService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        (EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)? result;
        try
        {
            result = await documentService
                .RetrieveDocumentAsync(caller.TenantId, documentId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "ATLAS.DOCUMENT_INTEGRITY_MISMATCH",
                detail: ex.Message);
        }

        if (result is null)
        {
            return TypedResults.NotFound();
        }

        (EssentialDocumentDescriptor descriptor, EssentialDocumentPayload payload) = result.Value;
        httpContext.Response.Headers["X-Content-Sha256"] = payload.Sha256Digest;
        httpContext.Response.Headers.ETag = $"\"{payload.Sha256Digest}\"";
        return Results.File(payload.ContentBytes, payload.ContentType, SanitizeFileName(descriptor.FileName));
    }

    private static async Task<IResult> SignOffDocumentAsync(
        Guid documentId,
        [FromBody] SignOffEssentialDocumentRequest request,
        [FromServices] IAtlasDocumentService documentService,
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
                detail: "A verified single-use 21 CFR Part 11 X-Sig-Token is required for essential document sign-off.");
        }

        try
        {
            EssentialDocumentDescriptor signed = await documentService
                .SignOffDocumentAsync(
                    caller,
                    caller.TenantId,
                    documentId,
                    request.SigningIntent,
                    changeReason,
                    verifiedSigner,
                    signatureReceiptId,
                    request.ExpectedVersionIndex,
                    cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(signed);
        }
        catch (KeyNotFoundException)
        {
            return TypedResults.NotFound();
        }
        catch (AtlasDocumentConcurrencyException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "ATLAS.DOCUMENT_VERSION_CONFLICT",
                detail: ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "ATLAS.DOCUMENT_VERSION_CONFLICT",
                detail: "Essential document was modified concurrently before sign-off committed.");
        }
        catch (AtlasDocumentSelfApprovalForbiddenException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "ATLAS.DOCUMENT_SELF_APPROVAL_FORBIDDEN",
                detail: ex.Message);
        }
        catch (AtlasDocumentInvalidStateException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "ATLAS.DOCUMENT_SIGN_OFF_INVALID_STATE",
                detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.INVALID_SIGN_OFF_REQUEST",
                detail: ex.Message);
        }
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

    internal static string SanitizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "document.bin";
        }

        string baseName = Path.GetFileName(fileName.Replace('\\', '/')).Trim();
        char[] invalidChars = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(baseName.Length);
        foreach (char ch in baseName)
        {
            if (char.IsControl(ch) || ch is '"' or '\'' or ';' or '/' or '\\' || invalidChars.Contains(ch))
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(ch);
            }
        }

        string sanitized = sb.ToString().Trim('.', ' ');
        return string.IsNullOrWhiteSpace(sanitized) ? "document.bin" : sanitized;
    }
}
