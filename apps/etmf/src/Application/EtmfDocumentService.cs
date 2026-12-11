using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Endpoints;
using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Apps.Etmf.Services;
using Cadence.Kernel.Time;
using Cadence.Security.Rbac;
using Cadence.Storage;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Etmf.Application;

public interface IEtmfDocumentService
{
    Task<IResult> GetDocumentsAsync(
        string? studyId,
        int? zone,
        string? siteId,
        HttpContext httpContext,
        CancellationToken ct,
        string? artifactCode = null,
        string? section = null);

    Task<IResult> GetDocumentByIdAsync(
        string documentId,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> DownloadDocumentContentAsync(
        string documentId,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> SubmitDocumentForQcAsync(
        string documentId,
        SubmitDocumentForQcRequest request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> UpdateDocumentTaxonomyAsync(
        string documentId,
        UpdateDocumentTaxonomyRequest request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> IngestDocumentAsync(
        IngestDocumentRequest request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> GetCompletenessAsync(
        string? studyId,
        string? milestone,
        string? siteId,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> SignDocumentAsync(
        string documentId,
        SignDocumentRequest request,
        HttpContext httpContext,
        CancellationToken ct);
}

public sealed partial class EtmfDocumentService(
    EtmfDbContext dbContext,
    IEtmfUnitOfWork unitOfWork,
    IClock clock,
    IStoragePort<byte[]>? storage = null,
    IEtmfCompletenessWebhookPublisher? completenessPublisher = null) : IEtmfDocumentService
{
    public async Task<IResult> GetDocumentsAsync(
        string? studyId,
        int? zone,
        string? siteId,
        HttpContext httpContext,
        CancellationToken ct,
        string? artifactCode = null,
        string? section = null)
    {
        if (EtmfClassificationEngine.TryScopeDocumentsQuery(
            dbContext.TmfDocuments.AsNoTracking(),
            httpContext,
            studyId,
            siteId,
            out var query) is { } scopeDenied)
        {
            return scopeDenied;
        }

        string? requestedArtifactCode = !string.IsNullOrWhiteSpace(artifactCode)
            ? artifactCode
            : httpContext.Request.Query["artifact_code"].FirstOrDefault();
        string? requestedSection = !string.IsNullOrWhiteSpace(section)
            ? section
            : httpContext.Request.Query["section"].FirstOrDefault();

        if (zone.HasValue)
        {
            query = query.Where(d => d.Zone == zone.Value);
        }

        if (!string.IsNullOrWhiteSpace(requestedSection))
        {
            var normalizedSection = requestedSection.Trim();
            query = query.Where(d => d.Section == normalizedSection);
        }

        if (!string.IsNullOrWhiteSpace(requestedArtifactCode))
        {
            var normalizedArtifactCode = requestedArtifactCode.Trim();
            query = query.Where(d => d.ArtifactCode == normalizedArtifactCode);
        }

        var docs = await query
            .Select(d => new TmfDocumentSummaryDto(
                d.Id,
                d.StudyId,
                d.SiteId,
                d.Zone,
                d.Section,
                d.ArtifactCode,
                d.ArtifactType,
                d.Filename,
                d.MimeType,
                d.Status,
                d.ApprovalStatus,
                d.TaxonomyVersion,
                d.VersionIndex,
                d.CreatedAt,
                d.CreatedBy,
                d.ReasonForChange,
                d.Signer,
                d.SigningTimestamp,
                d.IsRedacted,
                d.DocumentOwnerId,
                d.ProtocolVersionTag,
                d.ProtocolVersionIndex,
                d.ProtocolVersionStatus,
                d.DocumentType,
                d.IssueDate,
                d.ExpirationDate,
                d.CorrelationKey,
                d.ContentChecksum,
                d.SourceSystem,
                d.SyncStatus,
                d.ObjectKey))
            .ToListAsync(ct);

        return TypedResults.Ok(docs);
    }

    public async Task<IResult> GetDocumentByIdAsync(
        string documentId,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var doc = await dbContext.TmfDocuments
            .AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => new TmfDocumentDetailDto(
                d.Id,
                d.StudyId,
                d.SiteId,
                d.Zone,
                d.Section,
                d.ArtifactCode,
                d.ArtifactType,
                d.Filename,
                d.MimeType,
                d.Status,
                d.ApprovalStatus,
                d.TaxonomyVersion,
                d.VersionIndex,
                d.CreatedAt,
                d.CreatedBy,
                d.ReasonForChange,
                d.Signer,
                d.SigningTimestamp,
                d.IsRedacted,
                d.DocumentOwnerId,
                d.ProtocolVersionTag,
                d.ProtocolVersionIndex,
                d.ProtocolVersionStatus,
                d.DocumentType,
                d.IssueDate,
                d.ExpirationDate,
                d.CorrelationKey,
                d.ContentChecksum,
                d.SourceSystem,
                d.SyncStatus,
                d.ObjectKey,
                d.MetadataJson,
                d.SignatureManifestation,
                d.RedactionManifestJson,
                d.RedactionSourceId,
                d.IdempotencyKey))
            .FirstOrDefaultAsync(ct);
        if (doc is null || ClinicalScopeGuard.RequireStudyAndOptionalSite(httpContext, doc.StudyCode, doc.SiteCode, allowUnassignedSiteForScopedCaller: true) is not null)
        {
            return TypedResults.NotFound(new { error = $"Document '{documentId}' not found." });
        }

        return TypedResults.Ok(doc);
    }

    public async Task<IResult> DownloadDocumentContentAsync(
        string documentId,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var doc = await dbContext.TmfDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (doc == null)
        {
            return TypedResults.NotFound(new { error = $"Document '{documentId}' not found." });
        }

        if (EtmfClassificationEngine.CheckStudyAndOptionalSiteScope(httpContext, doc.StudyId, doc.SiteId) is { } scopeDenied)
        {
            return scopeDenied;
        }

        byte[]? bytes = null;
        string? verifiedSha256 = null;

        if (storage is not null && !string.IsNullOrWhiteSpace(doc.ObjectKey))
        {
            try
            {
                (bytes, verifiedSha256) = await storage.GetObjectAsync(doc.ObjectKey, ct);
            }
            catch (StorageIntegrityException ex)
            {
                return TypedResults.Problem(
                    title: "Document integrity check failed",
                    detail: ex.Message,
                    statusCode: StatusCodes.Status409Conflict);
            }
            catch (StorageObjectNotFoundException)
            {
                bytes = null;
            }
        }

        if (bytes is null)
        {
            if (string.IsNullOrEmpty(doc.Content))
            {
                return TypedResults.NotFound(new { error = $"Stored binary content for document '{documentId}' was not found." });
            }

            byte[] fallbackBytes = Encoding.UTF8.GetBytes(doc.Content);
            string fallbackSha256 = EtmfClassificationEngine.ComputeSha256(fallbackBytes);
            if (!string.IsNullOrWhiteSpace(doc.ContentChecksum)
                && !string.Equals(doc.ContentChecksum, fallbackSha256, StringComparison.OrdinalIgnoreCase))
            {
                return TypedResults.NotFound(new { error = $"Stored binary content for document '{documentId}' is unavailable." });
            }

            bytes = fallbackBytes;
            verifiedSha256 = fallbackSha256;
        }
        else if (!string.IsNullOrWhiteSpace(doc.ContentChecksum)
            && !string.Equals(doc.ContentChecksum, verifiedSha256, StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.Problem(
                title: "Document integrity check failed",
                detail: $"Stored SHA-256 digest '{verifiedSha256}' does not match recorded ContentChecksum '{doc.ContentChecksum}'.",
                statusCode: StatusCodes.Status409Conflict);
        }

        verifiedSha256 ??= EtmfClassificationEngine.ComputeSha256(bytes);
        httpContext.Response.Headers["X-Content-SHA256"] = verifiedSha256;
        httpContext.Response.Headers.CacheControl = "no-store";

        var mimeType = string.IsNullOrWhiteSpace(doc.MimeType) ? "application/pdf" : doc.MimeType;
        return TypedResults.File(bytes, mimeType);
    }

    public async Task<IResult> SubmitDocumentForQcAsync(
        string documentId,
        SubmitDocumentForQcRequest request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? reason = EtmfClassificationEngine.ResolveChangeReason(request.ReasonForChange, httpContext);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length < 10)
        {
            return TypedResults.BadRequest(new { error = "21 CFR Part 11 requires a reason_for_change of at least 10 characters." });
        }

        var doc = await dbContext.TmfDocuments.FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (doc == null)
        {
            return TypedResults.NotFound(new { error = $"Document with ID '{documentId}' not found." });
        }

        if (EtmfClassificationEngine.CheckStudyAndOptionalSiteScope(httpContext, doc.StudyId, doc.SiteId) is { } scopeDenied)
        {
            return scopeDenied;
        }

        if (!string.Equals(doc.Status, TmfDocumentLifecycleState.Draft, StringComparison.OrdinalIgnoreCase))
        {
            var allowed = TmfDocument.GetAllowedTransitions(doc.Status);
            var allowedStr = allowed.Count > 0 ? string.Join(", ", allowed) : "None";
            return TypedResults.BadRequest(new
            {
                error = $"Cannot submit document with status '{doc.Status}' for Technical QC. Only 'DRAFT' documents can be submitted. Allowed transitions from '{doc.Status}': {allowedStr}."
            });
        }

        var now = clock.UtcNow;
        var user = CallerScope.RequiredUserId(httpContext, "An admitted eTMF request has no signed caller.");
        var roles = CallerScope.Roles(httpContext);

        var currentSeq = await dbContext.TmfDocumentQcTransitions
            .Where(t => t.DocumentId == documentId)
            .MaxAsync(t => (int?)t.TransitionSequence, ct) ?? 0;

        long baselineVersion = dbContext.Entry(doc).Property(x => x.VersionIndex).OriginalValue;
        var transition = doc.StageForQc(user, roles, reason, now, currentSeq + 1);
        dbContext.TmfDocumentQcTransitions.Add(transition);

        var report = EtmfClassificationEngine.PerformClassification(
            docId: doc.Id,
            filename: doc.Filename,
            mimeType: doc.MimeType,
            content: doc.Content,
            hint: doc.ArtifactType,
            now: now,
            sha256Override: doc.ContentChecksum);
        doc.MetadataJson = JsonSerializer.Serialize(new
        {
            document_intelligence = report,
            assigned_cra = request.AssignedCra
        });
        doc.VersionIndex = baselineVersion + 1;
        dbContext.TmfDocumentRevisions.Add(TmfDocumentRevision.FromDocument(doc, now, user));

        dbContext.TmfAuditLogs.Add(new TmfAuditLog
        {
            Timestamp = now,
            UserId = user,
            UserRole = roles,
            Action = "SUBMIT_TECHNICAL_QC",
            DocumentId = documentId,
            Details = $"Submitted draft document {doc.Filename} to TECHNICAL_QC.",
            ReasonForChange = reason
        });

        await unitOfWork.PersistAuditedChangesAsync(ct);

        if (completenessPublisher is not null && !string.IsNullOrWhiteSpace(doc.SiteId))
        {
            await completenessPublisher.PublishSiteActivationCompletenessAsync(
                dbContext: dbContext,
                studyId: doc.StudyId,
                siteId: doc.SiteId,
                tenantId: CallerScope.TenantId(httpContext),
                reasonForChange: reason,
                ct: ct);
        }

        return TypedResults.Ok(doc);
    }
}
