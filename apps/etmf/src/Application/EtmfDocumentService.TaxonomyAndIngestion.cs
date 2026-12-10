using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Endpoints;
using Cadence.Apps.Etmf.Services;
using Cadence.Kernel.Explanations;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Etmf.Application;

public sealed partial class EtmfDocumentService
{
    public async Task<IResult> UpdateDocumentTaxonomyAsync(
        string documentId,
        UpdateDocumentTaxonomyRequest request,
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

        bool isDraft = string.Equals(doc.Status, TmfDocumentLifecycleState.Draft, StringComparison.OrdinalIgnoreCase);
        bool isTechnicalQc = string.Equals(doc.Status, TmfDocumentLifecycleState.TechnicalQc, StringComparison.OrdinalIgnoreCase);
        if (!isDraft && !isTechnicalQc)
        {
            return TypedResults.Problem(
                title: "Document taxonomy is locked",
                detail: $"Cannot update taxonomy for document '{documentId}' in '{doc.Status}' status. Taxonomy overrides are only permitted in 'DRAFT' or 'TECHNICAL_QC' status.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "ETMF_TAXONOMY_LOCKED",
                });
        }

        if (isTechnicalQc
            && !PermissionMatrix.HasPermission(ClinicalScopeGuard.ResolvePrincipal(httpContext), "etmf_document:transition_clinical_qc"))
        {
            const string detail = "Updating taxonomy on a document staged in Technical QC requires a Clinical Research Associate, Clinical Monitor, Sponsor Data Manager, or System Administrator role.";
            return TypedResults.Problem(
                title: "Forbidden",
                detail: detail,
                statusCode: StatusCodes.Status403Forbidden,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "FORBIDDEN_PERMISSION",
                    ["explanation"] = ProblemExplanation.From(new Explanation(
                        Claim: detail,
                        Producer: RbacExplanationBuilder.RbacProducer,
                        Subject: null,
                        Steps: [new ExplanationStep(detail, [])],
                        Conditions:
                        [
                            EvaluatedCondition.Unsatisfied(
                                RbacExplanationBuilder.RolePermissionCondition,
                                "Assign a Clinical Research Associate, Clinical Monitor, Sponsor Data Manager, or System Administrator role to reclassify documents during Technical QC."),
                        ],
                        NextActions:
                        [
                            new NextAction(
                                "Ask an assigned Clinical Research Associate or Sponsor Data Manager to reclassify this document during Technical QC review.",
                                Capability: "etmf_document:transition_clinical_qc"),
                        ])),
                });
        }

        int targetZone = request.Zone ?? doc.Zone;
        string targetSection = !string.IsNullOrWhiteSpace(request.Section) ? request.Section.Trim() : doc.Section;
        string targetArtifactCode = !string.IsNullOrWhiteSpace(request.ArtifactCode) ? request.ArtifactCode.Trim() : doc.ArtifactCode;
        string targetArtifactType = !string.IsNullOrWhiteSpace(request.ArtifactType) ? request.ArtifactType.Trim() : doc.ArtifactType;

        if (!string.IsNullOrWhiteSpace(request.ArtifactCode))
        {
            var taxonomyValidation = Cadence.Core.Domain.Tmf.DiaTmfTaxonomy.ValidateArtifactCode(targetArtifactCode);
            if (taxonomyValidation.IsFailure)
            {
                return TypedResults.BadRequest(new { error = taxonomyValidation.Error!.Description });
            }

            var resolved = taxonomyValidation.Value!;
            if (request.Zone is null && string.IsNullOrWhiteSpace(request.Section))
            {
                targetZone = resolved.Zone;
                targetSection = resolved.Section;
            }
            else
            {
                var fullValidation = Cadence.Core.Domain.Tmf.DiaTmfTaxonomy.ValidateClassification(targetZone, targetSection, targetArtifactCode);
                if (fullValidation.IsFailure)
                {
                    return TypedResults.BadRequest(new { error = fullValidation.Error!.Description });
                }
            }

            if (string.IsNullOrWhiteSpace(request.ArtifactType))
            {
                targetArtifactType = resolved.ArtifactName;
            }
        }

        if (targetZone <= 0 || !TmfDocument.IsValidPathSegment(targetSection) || string.IsNullOrWhiteSpace(targetArtifactType))
        {
            return TypedResults.BadRequest(new { error = "Valid zone, section, and artifact_type are required for taxonomy updates." });
        }

        long baselineVersion = dbContext.Entry(doc).Property(x => x.VersionIndex).OriginalValue;
        var previous = $"Z{doc.Zone}/{doc.Section}/{doc.ArtifactCode} ({doc.ArtifactType})";
        try
        {
            doc.OverrideTaxonomy(targetZone, targetSection, targetArtifactType, targetArtifactCode);
        }
        catch (InvalidStateTransitionException ex)
        {
            return TypedResults.Problem(
                title: "Document taxonomy is locked",
                detail: ex.Message,
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "ETMF_TAXONOMY_LOCKED",
                });
        }

        doc.ReasonForChange = reason;
        doc.VersionIndex = baselineVersion + 1;

        var now = clock.UtcNow;
        var user = CallerScope.RequiredUserId(httpContext, "An admitted eTMF request has no signed caller.");
        var roles = CallerScope.Roles(httpContext);
        dbContext.TmfDocumentRevisions.Add(TmfDocumentRevision.FromDocument(doc, now, user));

        dbContext.TmfAuditLogs.Add(new TmfAuditLog
        {
            Timestamp = now,
            UserId = user,
            UserRole = roles,
            Action = "TAXONOMY_UPDATE",
            DocumentId = documentId,
            Details = $"Updated taxonomy from {previous} to Z{doc.Zone}/{doc.Section}/{doc.ArtifactCode} ({doc.ArtifactType}).",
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

    public async Task<IResult> IngestDocumentAsync(
        IngestDocumentRequest request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.StudyId))
        {
            return TypedResults.BadRequest(new { error = "study_id is required: every document is filed in a study." });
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

        if (request.Section is not null && !TmfDocument.IsValidPathSegment(request.Section))
        {
            return TypedResults.BadRequest(new
            {
                error = "section must be a single valid taxonomy section segment without path separators, control characters, or '.' / '..' segments."
            });
        }

        string effectiveReason = EtmfClassificationEngine.ResolveChangeReason(request.ReasonForChange, httpContext) ?? "Initial filing";
        if (effectiveReason.Length < 10)
        {
            return TypedResults.BadRequest(new { error = "21 CFR Part 11 requires a reason_for_change of at least 10 characters." });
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

        int resolvedZone = request.Zone > 0 ? request.Zone : 1;
        string resolvedSection = request.Section ?? "01.01";
        string resolvedArtifactCode = !string.IsNullOrWhiteSpace(request.ArtifactCode) ? request.ArtifactCode.Trim() : "01.01.01";
        string resolvedArtifactType = !string.IsNullOrWhiteSpace(request.ArtifactType) ? request.ArtifactType.Trim() : "Clinical Trial Protocol";

        if (!string.IsNullOrWhiteSpace(request.ArtifactCode))
        {
            var codeValidation = Cadence.Core.Domain.Tmf.DiaTmfTaxonomy.ValidateArtifactCode(resolvedArtifactCode);
            if (codeValidation.IsFailure)
            {
                return TypedResults.BadRequest(new { error = codeValidation.Error!.Description });
            }

            var canonical = codeValidation.Value!;
            if (request.Zone > 0 || !string.IsNullOrWhiteSpace(request.Section))
            {
                var fullValidation = Cadence.Core.Domain.Tmf.DiaTmfTaxonomy.ValidateClassification(
                    request.Zone > 0 ? request.Zone : canonical.Zone,
                    request.Section,
                    resolvedArtifactCode);
                if (fullValidation.IsFailure)
                {
                    return TypedResults.BadRequest(new { error = fullValidation.Error!.Description });
                }
            }

            resolvedZone = canonical.Zone;
            resolvedSection = canonical.Section;
            if (string.IsNullOrWhiteSpace(request.ArtifactType))
            {
                resolvedArtifactType = canonical.ArtifactName;
            }
        }

        var now = clock.UtcNow;
        var user = CallerScope.RequiredUserId(httpContext, "An admitted eTMF request has no signed caller.");
        var roles = CallerScope.Roles(httpContext);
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

        var doc = TmfDocument.CreateDraft(
            id: docId,
            studyId: request.StudyId,
            filename: request.Filename,
            createdBy: user,
            createdAt: now.UtcDateTime,
            reasonForChange: effectiveReason,
            siteId: request.SiteId,
            zone: resolvedZone,
            section: resolvedSection,
            artifactCode: resolvedArtifactCode,
            artifactType: resolvedArtifactType,
            content: textExcerpt,
            mimeType: mimeType,
            taxonomyVersion: request.TaxonomyVersion ?? Cadence.Core.Domain.Tmf.DiaTmfTaxonomy.DefaultEdition,
            objectKey: objectKey,
            contentChecksum: contentChecksum
        );

        dbContext.TmfDocuments.Add(doc);
        dbContext.TmfDocumentRevisions.Add(TmfDocumentRevision.FromDocument(doc, now, user));
        dbContext.TmfAuditLogs.Add(new TmfAuditLog
        {
            Timestamp = now,
            UserId = user,
            UserRole = roles,
            Action = "INGEST_DRAFT",
            DocumentId = docId,
            Details = $"Ingested draft document {request.Filename} in study {request.StudyId} (SHA-256: {contentChecksum}).",
            ReasonForChange = effectiveReason
        });
        await unitOfWork.PersistAuditedChangesAsync(ct);

        if (completenessPublisher is not null && !string.IsNullOrWhiteSpace(request.SiteId))
        {
            await completenessPublisher.PublishSiteActivationCompletenessAsync(
                dbContext: dbContext,
                studyId: request.StudyId,
                siteId: request.SiteId,
                tenantId: CallerScope.TenantId(httpContext),
                reasonForChange: effectiveReason,
                ct: ct);
        }

        return TypedResults.Created($"/api/v1/etmf/documents/{docId}", doc);
    }
}
