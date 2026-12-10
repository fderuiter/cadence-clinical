using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Endpoints;
using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Apps.Etmf.Services;
using Cadence.Core.Domain;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Time;
using Cadence.Security.Rbac;
using Cadence.Storage;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Etmf.Application;

public interface IEtmfQcService
{
    Task<IResult> StageQcDocumentAsync(
        StageDocumentQCRequest request,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> GetQcQueueAsync(
        string? studyId,
        string? siteId,
        HttpContext httpContext,
        CancellationToken ct);

    Task<IResult> ReviewQcDocumentAsync(
        string docId,
        CraqcReviewRequest request,
        HttpContext httpContext,
        CancellationToken ct);
}

public sealed class EtmfQcService(
    EtmfDbContext dbContext,
    IEtmfUnitOfWork unitOfWork,
    IClock clock,
    IEtmfCompletenessWebhookPublisher? completenessPublisher = null,
    IStoragePort<byte[]>? storage = null) : IEtmfQcService
{
    private static readonly JsonSerializerOptions QcMetadataJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record QcMetadataEnvelope(
        [property: JsonPropertyName("document_intelligence")] DocumentIntelligenceReport? DocumentIntelligence,
        [property: JsonPropertyName("assigned_cra")] string? AssignedCra = null);

    private sealed record QcQueueRowProjection(
        string Id,
        string StudyCode,
        string? SiteCode,
        string Filename,
        string MimeType,
        string ArtifactType,
        string Status,
        DateTime CreatedAt,
        string CreatedBy,
        string? ContentChecksum,
        string? MetadataJson,
        string FallbackContent);
    public async Task<IResult> StageQcDocumentAsync(
        StageDocumentQCRequest request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? reason = EtmfClassificationEngine.ResolveChangeReason(request.ReasonForChange, httpContext);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length < 10)
        {
            return TypedResults.BadRequest(new { error = "21 CFR Part 11 requires a reason_for_change of at least 10 characters." });
        }

        if (EtmfClassificationEngine.CheckStudyAndOptionalSiteScope(httpContext, request.StudyId, request.SiteId) is { } scopeDenied)
        {
            return scopeDenied;
        }

        if (!TmfDocument.IsValidPathSegment(request.Filename))
        {
            return TypedResults.BadRequest(new
            {
                error = "filename must be a single valid file name without path separators, control characters, or '.' / '..' segments."
            });
        }

        if (!EtmfClassificationEngine.TryDecodeDocumentPayload(
            request.ContentBase64,
            request.Content,
            out var payloadBytes,
            out var textExcerpt,
            out var payloadError))
        {
            return TypedResults.BadRequest(new { error = payloadError });
        }

        var now = clock.UtcNow;
        var docId = "DOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var mimeType = request.MimeType ?? "application/pdf";
        var (objectKey, contentChecksum) = await EtmfClassificationEngine.PersistBinaryPayloadAsync(
            storage,
            request.StudyId,
            docId,
            request.Filename,
            mimeType,
            payloadBytes,
            ct);

        var report = EtmfClassificationEngine.PerformClassification(
            docId: docId,
            filename: request.Filename,
            mimeType: mimeType,
            content: textExcerpt,
            hint: request.ArtifactHint,
            now: now,
            sha256Override: contentChecksum);

        var user = CallerScope.RequiredUserId(httpContext, "An admitted eTMF request has no signed caller.");
        var roles = CallerScope.Roles(httpContext);

        var doc = TmfDocument.CreateForTechnicalQc(
            id: docId,
            studyId: request.StudyId,
            filename: request.Filename,
            createdBy: user,
            actorRole: roles,
            timestamp: now,
            reasonForChange: reason,
            siteId: request.SiteId,
            zone: report.PrimaryClassification.Zone,
            section: report.PrimaryClassification.Section,
            artifactCode: report.PrimaryClassification.ArtifactCode,
            artifactType: report.PrimaryClassification.ArtifactType,
            content: textExcerpt,
            mimeType: mimeType,
            taxonomyVersion: request.TaxonomyVersion ?? "v3.2.0-complete",
            metadataJson: JsonSerializer.Serialize(new
            {
                document_intelligence = report,
                assigned_cra = request.AssignedCra
            }),
            objectKey: objectKey,
            contentChecksum: contentChecksum
        );

        dbContext.TmfDocuments.Add(doc);
        dbContext.TmfDocumentRevisions.Add(TmfDocumentRevision.FromDocument(doc, now, user));
        foreach (var tr in doc.Transitions)
        {
            dbContext.TmfDocumentQcTransitions.Add(tr);
        }

        var audit = new TmfAuditLog
        {
            Timestamp = now,
            UserId = user,
            UserRole = roles,
            Action = "STAGE_QC",
            DocumentId = docId,
            Details = $"Staged document {request.Filename} for CRA QC in study {request.StudyId}.",
            ReasonForChange = reason
        };
        dbContext.TmfAuditLogs.Add(audit);

        await unitOfWork.PersistAuditedChangesAsync(ct);

        if (completenessPublisher is not null && !string.IsNullOrWhiteSpace(request.SiteId))
        {
            await completenessPublisher.PublishSiteActivationCompletenessAsync(
                dbContext: dbContext,
                studyId: request.StudyId,
                siteId: request.SiteId,
                tenantId: CallerScope.TenantId(httpContext),
                reasonForChange: reason,
                ct: ct);
        }

        var stagingItem = new CraqcStagingItem(
            DocumentId: docId,
            StudyId: request.StudyId,
            SiteId: request.SiteId,
            Filename: request.Filename,
            Status: "TECHNICAL_QC",
            IntelligenceReport: report,
            StagedAt: now,
            StagedBy: user,
            QcAssignedTo: request.AssignedCra,
            DiscrepancyNotes: report.ConfidenceTier == "LOW" ? ["Low classification confidence score"] : []
        );

        return TypedResults.Created($"/api/v1/etmf/documents/{docId}", stagingItem);
    }

    public async Task<IResult> GetQcQueueAsync(
        string? studyId,
        string? siteId,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (EtmfClassificationEngine.TryScopeDocumentsQuery(
            dbContext.TmfDocuments.AsNoTracking(),
            httpContext,
            studyId,
            siteId,
            out var scopedDocs) is { } scopeDenied)
        {
            return scopeDenied;
        }

        var query = scopedDocs.Where(d => d.Status == "TECHNICAL_QC");

        var docs = await query
            .Select(d => new QcQueueRowProjection(
                d.Id,
                d.StudyId,
                d.SiteId,
                d.Filename,
                d.MimeType,
                d.ArtifactType,
                d.Status,
                d.CreatedAt,
                d.CreatedBy,
                d.ContentChecksum,
                d.MetadataJson,
                d.MetadataJson == null ? d.Content : string.Empty))
            .ToListAsync(ct);

        var stagingItems = docs.Select(doc =>
        {
            DocumentIntelligenceReport? report = null;
            string? assignedCra = null;
            if (!string.IsNullOrEmpty(doc.MetadataJson))
            {
                try
                {
                    var envelope = JsonSerializer.Deserialize<QcMetadataEnvelope>(doc.MetadataJson, QcMetadataJsonOptions);
                    report = envelope?.DocumentIntelligence;
                    if (!string.IsNullOrWhiteSpace(envelope?.AssignedCra))
                    {
                        assignedCra = envelope.AssignedCra;
                    }
                }
                catch (JsonException)
                {
                    report = null;
                }
            }

            report ??= EtmfClassificationEngine.PerformClassification(
                doc.Id, doc.Filename, doc.MimeType, doc.FallbackContent, doc.ArtifactType, clock.UtcNow, doc.ContentChecksum);

            return new CraqcStagingItem(
                DocumentId: doc.Id,
                StudyId: doc.StudyCode,
                SiteId: doc.SiteCode,
                Filename: doc.Filename,
                Status: doc.Status,
                IntelligenceReport: report,
                StagedAt: new DateTimeOffset(doc.CreatedAt, TimeSpan.Zero),
                StagedBy: doc.CreatedBy,
                QcAssignedTo: assignedCra,
                DiscrepancyNotes: report.ConfidenceTier == "LOW" ? ["Low classification confidence score"] : []
            );
        }).ToList();

        return TypedResults.Ok(stagingItems);
    }

    public async Task<IResult> ReviewQcDocumentAsync(
        string docId,
        CraqcReviewRequest request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? reason = EtmfClassificationEngine.ResolveChangeReason(request.ReasonForChange, httpContext);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length < 10)
        {
            return TypedResults.BadRequest(new { error = "21 CFR Part 11 requires a reason_for_change of at least 10 characters." });
        }

        var doc = await dbContext.TmfDocuments.FirstOrDefaultAsync(d => d.Id == docId, ct);
        if (doc == null)
        {
            return TypedResults.NotFound(new { error = $"Document with ID '{docId}' not found." });
        }

        if (EtmfClassificationEngine.CheckStudyAndOptionalSiteScope(httpContext, doc.StudyId, doc.SiteId) is { } scopeDenied)
        {
            return scopeDenied;
        }

        var decision = request.Decision.ToUpperInvariant();
        if (decision != "ACCEPT" && decision != "OVERRIDE" && decision != "REJECT")
        {
            return TypedResults.BadRequest(new { error = $"Invalid decision '{request.Decision}'. Allowed values: ACCEPT, OVERRIDE, REJECT." });
        }

        if (!string.Equals(doc.Status, TmfDocumentLifecycleState.TechnicalQc, StringComparison.OrdinalIgnoreCase))
        {
            var allowed = TmfDocument.GetAllowedTransitions(doc.Status);
            var allowedStr = allowed.Count > 0 ? string.Join(", ", allowed) : "None";
            return TypedResults.BadRequest(new
            {
                error = $"Cannot review document with status '{doc.Status}'. Only documents in 'TECHNICAL_QC' status can be reviewed. Allowed transitions from '{doc.Status}': {allowedStr}."
            });
        }

        var now = clock.UtcNow;
        var user = CallerScope.RequiredUserId(httpContext, "An admitted eTMF request has no signed caller.");
        var roles = CallerScope.Roles(httpContext);

        var transitions = await dbContext.TmfDocumentQcTransitions
            .AsNoTracking()
            .Where(t => t.DocumentId == docId)
            .OrderByDescending(t => t.TransitionSequence)
            .Select(t => new { t.TransitionSequence, t.ToStatus, t.ActorId })
            .ToListAsync(ct);

        int currentSeq = transitions.Count > 0 ? transitions[0].TransitionSequence : 0;
        string? latestTechnicalQcActorId = transitions
            .FirstOrDefault(t => string.Equals(t.ToStatus, TmfDocumentLifecycleState.TechnicalQc, StringComparison.OrdinalIgnoreCase))
            ?.ActorId;

        if (decision != "REJECT")
        {
            var canApprove = doc.CanApprove(user, latestTechnicalQcActorId);
            if (canApprove.IsFailure && canApprove.Error!.Type == ErrorType.Forbidden)
            {
                string detail = canApprove.Error.Description;
                return TypedResults.Problem(
                    title: "Self-approval forbidden",
                    detail: detail,
                    statusCode: StatusCodes.Status403Forbidden,
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = canApprove.Error.Code,
                        ["explanation"] = ProblemExplanation.From(new Explanation(
                            Claim: detail,
                            Producer: RbacExplanationBuilder.RbacProducer,
                            Subject: null,
                            Steps: [new ExplanationStep(detail, [])],
                            Conditions:
                            [
                                EvaluatedCondition.Unsatisfied(
                                    "gxp.separation_of_duties",
                                    "Assign a second independent clinical reviewer who did not upload or stage this Trial Master File document."),
                            ],
                            NextActions:
                            [
                                new NextAction(
                                    "Ask another qualified Clinical Research Associate, Clinical Monitor, or Sponsor Data Manager to complete the QC review.",
                                    Capability: "etmf_document:transition_clinical_qc"),
                            ])),
                    });
            }
        }

        var previousTaxonomy = new EtmfArtifactTaxonomy(doc.ArtifactType, doc.ArtifactCode);

        if (decision == "OVERRIDE" && !string.IsNullOrWhiteSpace(request.OverrideArtifactCode))
        {
            var taxonomyValidation = Cadence.Core.Domain.Tmf.DiaTmfTaxonomy.ValidateArtifactCode(request.OverrideArtifactCode);
            if (taxonomyValidation.IsFailure)
            {
                return TypedResults.BadRequest(new { error = taxonomyValidation.Error!.Description });
            }

            var tax = taxonomyValidation.Value!;
            doc.OverrideTaxonomy(tax.Zone, tax.Section, tax.ArtifactName, tax.ArtifactCode);
        }

        var nextSeq = currentSeq + 1;

        TmfDocumentQcTransition transition;
        try
        {
            transition = decision == "REJECT"
                ? doc.Reject(user, roles, reason, now, nextSeq)
                : doc.Approve(user, roles, reason, now, nextSeq);
        }
        catch (InvalidStateTransitionException ex)
        {
            return TypedResults.BadRequest(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return TypedResults.BadRequest(new { error = ex.Message });
        }

        long baselineVersion = dbContext.Entry(doc).Property(x => x.VersionIndex).OriginalValue;
        doc.VersionIndex = baselineVersion + 1;
        if (decision != "REJECT")
        {
            string sigTokenId = EtmfDocumentService.ResolveVerifiedSigTokenId(httpContext);
            string manifestation = EtmfDocumentService.BuildSignatureManifestation(
                doc.Id,
                doc.VersionIndex,
                doc.ContentChecksum,
                user,
                now,
                $"QC_REVIEW_{decision}",
                sigTokenId);
            doc.RecordElectronicSignature(user, now, manifestation);
        }

        dbContext.TmfDocumentQcTransitions.Add(transition);
        dbContext.TmfDocumentRevisions.Add(TmfDocumentRevision.FromDocument(doc, now, user));

        var audit = new TmfAuditLog
        {
            Timestamp = now,
            UserId = user,
            UserRole = roles,
            Action = $"QC_REVIEW_{decision}",
            DocumentId = docId,
            Details = $"CRA QC Review decision: {decision}. Reason: {reason}",
            ReasonForChange = reason
        };
        dbContext.TmfAuditLogs.Add(audit);

        if (completenessPublisher is not null)
        {
            var reviewContext = new EtmfDocumentReviewContext(
                Current: new EtmfArtifactTaxonomy(doc.ArtifactType, doc.ArtifactCode),
                Previous: previousTaxonomy);

            completenessPublisher.EnqueueSiteActivationCompleteness(
                dbContext: dbContext,
                studyId: doc.StudyId,
                siteId: doc.SiteId,
                tenantId: CallerScope.TenantId(httpContext),
                reasonForChange: reason,
                reviewContext: reviewContext);
        }

        await unitOfWork.PersistAuditedChangesAsync(ct);

        if (completenessPublisher is not null)
        {
            await completenessPublisher.DispatchPendingOutboxMessagesAsync(dbContext, ct);
        }

        return TypedResults.Ok(doc);
    }
}
