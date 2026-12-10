using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Endpoints;
using Cadence.Apps.Etmf.Services;
using Cadence.Core.Domain;
using Cadence.Core.Domain.Tmf;
using Cadence.Kernel.Explanations;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Etmf.Application;

public sealed partial class EtmfDocumentService
{
    private static readonly HashSet<string> AllowedSigningReasons = new(StringComparer.OrdinalIgnoreCase)
    {
        "AUTHOR",
        "REVIEW",
        "APPROVAL",
        "SPONSOR_APPROVAL",
        "INVESTIGATOR_SIGNATURE",
        "TECHNICAL_QC",
        "CLINICAL_QC",
        "DATA_LOCK",
        "SYSTEM_SEAL",
        "PROTOCOL_APPROVAL",
        "REGULATORY_FORM_SIGNATURE",
        "TRAINING_ACKNOWLEDGEMENT",
        "SITE_VISIT_SIGN_OFF",
        "ADJUDICATION_SIGN_OFF",
        "ENDPOINT_ADJUDICATION",
    };

    public async Task<IResult> GetCompletenessAsync(
        string? studyId,
        string? milestone,
        string? siteId,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(studyId))
        {
            return TypedResults.BadRequest(new { error = "study_id is required." });
        }

        string normalizedStudyId = studyId.Trim();
        string normalizedMilestone = string.IsNullOrWhiteSpace(milestone) ? "SITE_ACTIVATION" : milestone.Trim();
        string? normalizedSiteId = string.IsNullOrWhiteSpace(siteId) ? null : siteId.Trim();

        if (EtmfClassificationEngine.CheckStudyAndOptionalSiteScope(httpContext, normalizedStudyId, normalizedSiteId) is { } scopeDenied)
        {
            return scopeDenied;
        }

        IQueryable<TmfExpectedDocument> expectedQuery = dbContext.TmfExpectedDocuments
            .AsNoTracking()
            .Where(e => e.StudyId == normalizedStudyId && e.Milestone == normalizedMilestone);

        if (normalizedSiteId is not null)
        {
            expectedQuery = expectedQuery.Where(e =>
                e.SiteId == normalizedSiteId || e.SiteId == null || e.SiteId == string.Empty);
        }

        List<TmfExpectedDocument> expectedRows = await expectedQuery
            .OrderBy(e => e.SiteId == null || e.SiteId == string.Empty ? 0 : 1)
            .ThenBy(e => e.Zone ?? int.MaxValue)
            .ThenBy(e => e.Section)
            .ThenBy(e => e.ArtifactType)
            .ThenBy(e => e.Id)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        IQueryable<TmfDocument> docsQuery = dbContext.TmfDocuments
            .AsNoTracking()
            .Where(d => d.StudyId == normalizedStudyId);

        if (normalizedSiteId is not null)
        {
            docsQuery = docsQuery.Where(d =>
                d.SiteId == normalizedSiteId || d.SiteId == null || d.SiteId == string.Empty);
        }

        List<TmfDocument> docs = await docsQuery
            .OrderBy(d => d.Id)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var expectedSpecs = expectedRows
            .Select(e => new TmfExpectedArtifactSpec(
                ArtifactType: e.ArtifactType,
                ArtifactCode: DiaTmfTaxonomy.TryResolveByName(e.ArtifactType, out var def) ? def?.ArtifactCode : null,
                SiteCode: string.IsNullOrWhiteSpace(e.SiteId) ? null : e.SiteId))
            .ToList();

        var filedSnapshots = docs
            .Select(d => new TmfFiledArtifactSnapshot(
                DocumentId: d.Id,
                SiteCode: d.SiteId,
                Status: d.Status,
                ArtifactType: d.ArtifactType,
                ArtifactCode: d.ArtifactCode,
                Filename: d.Filename,
                VersionIndex: d.VersionIndex,
                IsSigned: !string.IsNullOrWhiteSpace(d.Signer) && d.SigningTimestamp.HasValue,
                EffectiveAtUtc: d.SigningTimestamp ?? new DateTimeOffset(DateTime.SpecifyKind(d.CreatedAt, DateTimeKind.Utc))))
            .ToList();

        TmfCompletenessEvaluation evaluation = TmfCompletenessEvaluator.Evaluate(expectedSpecs, filedSnapshots);
        string scope = normalizedSiteId is not null ? "site" : "study";

        var response = new EtmfCompletenessResponse(
            StudyCode: normalizedStudyId,
            SiteCode: normalizedSiteId,
            Milestone: normalizedMilestone,
            IsComplete: evaluation.IsComplete,
            Scope: scope,
            ExpectedCount: evaluation.ExpectedCount,
            PresentCount: evaluation.PresentCount,
            CompletenessPercentage: evaluation.CompletenessPercentage,
            PresentArtifacts: evaluation.PresentArtifacts,
            MissingArtifacts: evaluation.MissingArtifacts,
            PerArtifactDetail: evaluation.PerArtifactDetail
                .Select(static d => new EtmfArtifactCompletenessDetailDto(
                    d.ArtifactType,
                    d.ArtifactCode,
                    d.Scope,
                    d.Status,
                    d.DocumentId,
                    d.VersionIndex))
                .ToList());

        return TypedResults.Ok(response);
    }

    public async Task<IResult> SignDocumentAsync(
        string documentId,
        SignDocumentRequest request,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.SigningReason)
            || !AllowedSigningReasons.Contains(request.SigningReason.Trim()))
        {
            return TypedResults.BadRequest(new
            {
                error = $"Invalid signing_reason '{request.SigningReason}'. A controlled 21 CFR Part 11 signing reason is required.",
            });
        }

        string normalizedSigningReason = request.SigningReason.Trim().ToUpperInvariant();
        string changeReason = EtmfClassificationEngine.ResolveChangeReason(null, httpContext)
            ?? $"21 CFR Part 11 Electronic Sign-Off ({normalizedSigningReason})";
        if (changeReason.Length < 10)
        {
            return TypedResults.BadRequest(new
            {
                error = "21 CFR Part 11 requires a reason_for_change of at least 10 characters.",
            });
        }

        var doc = await dbContext.TmfDocuments.FirstOrDefaultAsync(d => d.Id == documentId, ct).ConfigureAwait(false);
        if (doc is null)
        {
            return TypedResults.NotFound(new { error = $"Document with ID '{documentId}' not found." });
        }

        if (EtmfClassificationEngine.CheckStudyAndOptionalSiteScope(httpContext, doc.StudyId, doc.SiteId) is { } scopeDenied)
        {
            return scopeDenied;
        }

        if (string.Equals(doc.Status, TmfDocumentLifecycleState.Rejected, StringComparison.OrdinalIgnoreCase)
            || string.Equals(doc.Status, TmfDocumentLifecycleState.Archived, StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.Conflict(new
            {
                error = $"Cannot sign document '{documentId}' in terminal state '{doc.Status}'.",
            });
        }

        var now = clock.UtcNow;
        var user = CallerScope.RequiredUserId(httpContext, "An admitted eTMF request has no signed caller.");
        var roles = CallerScope.Roles(httpContext);

        if (string.Equals(doc.Status, TmfDocumentLifecycleState.TechnicalQc, StringComparison.OrdinalIgnoreCase))
        {
            var transitions = await dbContext.TmfDocumentQcTransitions
                .AsNoTracking()
                .Where(t => t.DocumentId == documentId)
                .OrderByDescending(t => t.TransitionSequence)
                .Select(t => new { t.TransitionSequence, t.ToStatus, t.ActorId })
                .ToListAsync(ct)
                .ConfigureAwait(false);

            int currentSeq = transitions.Count > 0 ? transitions[0].TransitionSequence : 0;
            string? latestTechnicalQcActorId = transitions
                .FirstOrDefault(t => string.Equals(t.ToStatus, TmfDocumentLifecycleState.TechnicalQc, StringComparison.OrdinalIgnoreCase))
                ?.ActorId;

            var canApprove = doc.CanApprove(user, latestTechnicalQcActorId);
            if (canApprove.IsFailure && canApprove.Error!.Type == ErrorType.Forbidden)
            {
                return BuildSelfApprovalProblem(
                    canApprove.Error.Code,
                    canApprove.Error.Description,
                    "Ask another qualified Clinical Research Associate, Clinical Monitor, or Sponsor Data Manager to sign off this document.");
            }

            var transition = doc.Approve(user, roles, changeReason, now, currentSeq + 1);
            dbContext.TmfDocumentQcTransitions.Add(transition);
        }

        string sigTokenId = ResolveVerifiedSigTokenId(httpContext);
        string manifestation = BuildSignatureManifestation(
            doc.Id,
            doc.VersionIndex + 1,
            doc.ContentChecksum,
            user,
            now,
            normalizedSigningReason,
            sigTokenId);

        long baselineVersion = dbContext.Entry(doc).Property(x => x.VersionIndex).OriginalValue;
        doc.VersionIndex = baselineVersion + 1;
        doc.ReasonForChange = changeReason;
        doc.RecordElectronicSignature(user, now, manifestation);

        dbContext.TmfDocumentRevisions.Add(TmfDocumentRevision.FromDocument(doc, now, user));
        dbContext.TmfAuditLogs.Add(new TmfAuditLog
        {
            Timestamp = now,
            UserId = user,
            UserRole = roles,
            Action = "DOCUMENT_SIGN_OFF",
            DocumentId = documentId,
            Details = $"21 CFR Part 11 sign-off by {user} ({normalizedSigningReason}). Manifestation: {manifestation}",
            ReasonForChange = changeReason,
        });

        if (completenessPublisher is not null)
        {
            var reviewContext = new EtmfDocumentReviewContext(
                Current: new EtmfArtifactTaxonomy(doc.ArtifactType, doc.ArtifactCode));
            completenessPublisher.EnqueueSiteActivationCompleteness(
                dbContext: dbContext,
                studyId: doc.StudyId,
                siteId: doc.SiteId,
                tenantId: CallerScope.TenantId(httpContext),
                reasonForChange: changeReason,
                reviewContext: reviewContext);
        }

        await unitOfWork.PersistAuditedChangesAsync(ct).ConfigureAwait(false);

        if (completenessPublisher is not null)
        {
            await completenessPublisher.DispatchPendingOutboxMessagesAsync(dbContext, ct).ConfigureAwait(false);
        }

        return TypedResults.Ok(MapToDetailDto(doc));
    }

    internal static string ResolveVerifiedSigTokenId(HttpContext httpContext)
    {
        if (httpContext.Items.TryGetValue(ElectronicSignatureEndpointFilter.VerifiedTokenItemKey, out object? verified)
            && verified is JwtSecurityToken token
            && !string.IsNullOrWhiteSpace(token.Id))
        {
            return token.Id;
        }

        return "unverified";
    }

    internal static string BuildSignatureManifestation(
        string documentId,
        long versionIndex,
        string? checksum,
        string signer,
        DateTimeOffset signedAtUtc,
        string meaning,
        string sigTokenId) =>
        $"Signed by {signer} at {signedAtUtc:O} | Meaning: {meaning} | Doc: {documentId} v{versionIndex} | SHA-256: {checksum ?? "N/A"} | Token: {sigTokenId}";

    internal static IResult BuildSelfApprovalProblem(string errorCode, string detail, string nextActionMessage)
    {
        return TypedResults.Problem(
            title: "Self-approval forbidden",
            detail: detail,
            statusCode: StatusCodes.Status403Forbidden,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = errorCode,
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
                            nextActionMessage,
                            Capability: "etmf_document:transition_clinical_qc"),
                    ])),
            });
    }

    private static TmfDocumentDetailDto MapToDetailDto(TmfDocument d) =>
        new(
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
            d.IdempotencyKey);
}
