using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Tmf;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Documents;

public sealed partial class AtlasDocumentService
{
    /// <summary>
    /// Closed set of canonical 21 CFR Part 11.50 approval signature meanings accepted for essential document sign-off.
    /// </summary>
    public static IReadOnlySet<string> AllowedSigningIntents { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "APPROVE_ESSENTIAL_DOCUMENT",
        "VERIFY_AND_APPROVE_TMF_ARTIFACT",
        "QC_APPROVE_ESSENTIAL_DOCUMENT",
    };

    public async Task<EssentialDocumentDescriptor?> RetrieveDocumentMetadataAsync(
        ClinicalTenantId tenantKey,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || documentId == Guid.Empty)
        {
            return null;
        }

        AtlasEssentialDocumentRecord? record = await _db.EssentialDocumentRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.TenantId == tenantKey, cancellationToken)
            .ConfigureAwait(false);

        return record is null ? null : MapToDescriptor(record);
    }

    public async Task<EssentialDocumentDescriptor> SignOffDocumentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        Guid documentId,
        string signingIntent,
        string reasonForChange,
        string verifiedSignerDisplayName,
        string signatureReceiptId,
        long? expectedVersionIndex,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, tenantKey);
        if (documentId == Guid.Empty)
        {
            throw new ArgumentException("DocumentId must be non-empty.", nameof(documentId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(signingIntent);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedSignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(signatureReceiptId);

        string trimmedIntent = signingIntent.Trim();
        if (!AllowedSigningIntents.Contains(trimmedIntent))
        {
            throw new ArgumentException(
                $"Unsupported 21 CFR Part 11 signing intent '{trimmedIntent}'. Allowed intents: {string.Join(", ", AllowedSigningIntents)}.",
                nameof(signingIntent));
        }

        string canonicalIntent = trimmedIntent.ToUpperInvariant();
        string trimmedReason = reasonForChange.Trim();
        string trimmedSigner = verifiedSignerDisplayName.Trim();
        string trimmedReceipt = signatureReceiptId.Trim();
        DateTimeOffset signedAtUtc = _clock.UtcNow;

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AtlasEssentialDocumentRecord? record = await _db.EssentialDocumentRecords
                .FirstOrDefaultAsync(d => d.Id == documentId && d.TenantId == tenantKey, ct)
                .ConfigureAwait(false);

            if (record is null)
            {
                throw new KeyNotFoundException($"Essential document '{documentId:D}' was not found.");
            }

            if (string.Equals(record.CreatedBy.Trim(), caller.ActorId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new AtlasDocumentSelfApprovalForbiddenException(caller.ActorId);
            }

            if (expectedVersionIndex.HasValue && record.VersionIndex != expectedVersionIndex.Value)
            {
                throw new AtlasDocumentConcurrencyException(expectedVersionIndex.Value, record.VersionIndex);
            }

            if (!string.Equals(record.Status, "DRAFT", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(record.Status, "PENDING_QC", StringComparison.OrdinalIgnoreCase))
            {
                throw new AtlasDocumentInvalidStateException(record.Status);
            }

            record.VersionIndex++;
            string manifestation = string.Create(
                CultureInfo.InvariantCulture,
                $"{trimmedSigner} | {canonicalIntent} | {signedAtUtc:O} | doc={record.Id:D} | v={record.VersionIndex} | sha256={record.Sha256Digest}");

            string payloadJson = JsonSerializer.Serialize(new
            {
                document_id = record.Id,
                version_index = record.VersionIndex,
                previous_status = record.Status,
                status = "APPROVED",
                sha256_digest = record.Sha256Digest,
                signer = trimmedSigner,
                signed_at_utc = signedAtUtc,
                signature_receipt_id = trimmedReceipt,
                signature_manifestation = manifestation,
                signing_intent = canonicalIntent,
            });

            GxPAuditChainEntry audit = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    tenantKey,
                    caller.ActorId,
                    "SIGN_OFF_ESSENTIAL_DOCUMENT",
                    "AtlasEssentialDocumentRecord",
                    record.Id.ToString("D"),
                    trimmedReason,
                    payloadJson,
                    signedAtUtc),
                ct).ConfigureAwait(false);

            record.Status = "APPROVED";
            record.Signer = trimmedSigner;
            record.SignedAtUtc = signedAtUtc;
            record.SignatureReceiptId = trimmedReceipt;
            record.SignatureManifestation = manifestation;
            record.ReasonForChange = trimmedReason;
            record.AuditBlockHash = audit.BlockHash;

            return MapToDescriptor(record);
        }, cancellationToken).ConfigureAwait(false);
    }

    internal static AtlasFilingCompletenessReport EvaluateCompletenessFromRecords(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        IReadOnlyList<string> expectedArtifactCodes,
        DateTimeOffset? cutoffUtc,
        IReadOnlyList<AtlasEssentialDocumentRecord> records,
        DateTimeOffset evaluatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(expectedArtifactCodes);
        ArgumentNullException.ThrowIfNull(records);

        List<TmfExpectedArtifactSpec> expectedSpecs = ResolveExpectedArtifactSpecs(siteKey, expectedArtifactCodes);
        return EvaluateCompletenessFromSpecs(tenantKey, studyKey, siteKey, expectedSpecs, cutoffUtc, records, evaluatedAtUtc);
    }

    private static List<TmfExpectedArtifactSpec> ResolveExpectedArtifactSpecs(
        ClinicalSiteId? siteKey,
        IReadOnlyList<string> expectedArtifactCodes)
    {
        IReadOnlyList<string> requestedCodes;
        if (expectedArtifactCodes.Count > 0)
        {
            requestedCodes = expectedArtifactCodes;
        }
        else if (siteKey.HasValue)
        {
            requestedCodes = ["05.02.01", "05.02.02", "05.02.03", "05.02.04"];
        }
        else
        {
            requestedCodes = ["01.01.01", "02.01.01", "05.02.01", "05.02.03"];
        }

        var expectedSpecs = new List<TmfExpectedArtifactSpec>(requestedCodes.Count);
        string? siteCodeFilter = siteKey?.Value.ToString("D");
        foreach (string rawCode in requestedCodes)
        {
            if (DiaTmfTaxonomy.TryResolveByCode(rawCode, out DiaTmfArtifactDefinition? byCode) && byCode is not null)
            {
                string? specSite = string.Equals(byCode.ScopeLevel, "Site", StringComparison.OrdinalIgnoreCase)
                    ? siteCodeFilter
                    : null;
                expectedSpecs.Add(new TmfExpectedArtifactSpec(byCode.ArtifactName, byCode.ArtifactCode, specSite));
                continue;
            }

            if (DiaTmfTaxonomy.TryResolveByName(rawCode, out DiaTmfArtifactDefinition? byName) && byName is not null)
            {
                string? specSite = string.Equals(byName.ScopeLevel, "Site", StringComparison.OrdinalIgnoreCase)
                    ? siteCodeFilter
                    : null;
                expectedSpecs.Add(new TmfExpectedArtifactSpec(byName.ArtifactName, byName.ArtifactCode, specSite));
                continue;
            }

            throw new ArgumentException(
                $"Expected artifact '{rawCode}' is not a valid DIA TMF {DiaTmfTaxonomy.DefaultEdition} code or artifact name.",
                nameof(expectedArtifactCodes));
        }

        return expectedSpecs;
    }

    private static AtlasFilingCompletenessReport EvaluateCompletenessFromSpecs(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        List<TmfExpectedArtifactSpec> expectedSpecs,
        DateTimeOffset? cutoffUtc,
        IReadOnlyList<AtlasEssentialDocumentRecord> records,
        DateTimeOffset evaluatedAtUtc)
    {
        var snapshots = records.Select(static r => new TmfFiledArtifactSnapshot(
            r.Id.ToString("D"),
            r.SiteKey.Value.ToString("D"),
            r.Status,
            r.ArtifactName,
            r.TmfZoneCode,
            r.FileName,
            r.VersionIndex,
            IsVerifiedSigned(r),
            r.FiledAtUtc)).ToArray();

        TmfCompletenessEvaluation evaluation = TmfCompletenessEvaluator.Evaluate(
            expectedSpecs,
            snapshots,
            cutoffUtc);

        var items = evaluation.PerArtifactDetail.Select(static d => new AtlasArtifactCompletenessItem(
            d.ArtifactCode,
            d.ArtifactType,
            d.Scope,
            d.Status,
            Guid.TryParse(d.DocumentId, out Guid parsedId) ? parsedId : null,
            d.VersionIndex)).ToArray();

        return new AtlasFilingCompletenessReport(
            tenantKey,
            studyKey,
            siteKey,
            DiaTmfTaxonomy.DefaultEdition,
            evaluation.IsComplete,
            evaluation.ExpectedCount,
            evaluation.PresentCount,
            evaluation.CompletenessPercentage,
            evaluation.PresentArtifacts,
            evaluation.MissingArtifacts,
            items,
            evaluatedAtUtc);
    }
}
