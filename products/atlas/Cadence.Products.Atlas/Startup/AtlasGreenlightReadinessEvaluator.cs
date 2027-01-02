using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Compliance;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Documents;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Startup;

/// <summary>
/// Loads live external site readiness inputs (eTMF compliance cache, filed essential documents, and DoA assignments),
/// computes deterministic readiness revisions, evaluates the six greenlight facets, and maps status projections.
/// </summary>
internal static class AtlasGreenlightReadinessEvaluator
{
    private const string SiteActivationMilestone = "SITE_ACTIVATION";

    internal sealed record ExternalReadinessSnapshot(
        bool HasVerifiedEssentialDocuments,
        bool HasActiveDoa,
        string ComplianceFingerprint,
        string DocumentsFingerprint,
        string DoaFingerprint,
        IReadOnlyList<string> MissingEssentialDocuments);

    internal sealed record FacetVerificationResult(
        bool EssentialDocumentsFiled,
        bool StaffDelegated,
        int CompletedCount,
        IReadOnlyList<string> UnfulfilledFacets);

    internal static async Task<ExternalReadinessSnapshot> LoadExternalReadinessSnapshotAsync(
        AtlasDbContext db,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        string? studyCode,
        string? siteCode,
        DateTimeOffset evaluatedAtUtc,
        CancellationToken cancellationToken)
    {
        string complianceFingerprint = "none";
        bool? complianceComplete = null;

        if (studyCode is not null && siteCode is not null)
        {
            var typedStudyCode = new AtlasStudyCode(studyCode);
            var typedSiteCode = new AtlasSiteCode(siteCode);
            SiteComplianceCache? compliance = await db.SiteComplianceCaches
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    c => c.TenantId == tenantKey
                        && c.StudyCode == typedStudyCode
                        && c.SiteCode == typedSiteCode
                        && c.Milestone == SiteActivationMilestone,
                    cancellationToken)
                .ConfigureAwait(false);

            if (compliance is not null)
            {
                complianceComplete = compliance.IsComplete;
                complianceFingerprint = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{compliance.Id:D}:{compliance.VersionIndex}:{compliance.Version}:{compliance.IsComplete}:{compliance.IsActivated}");
            }
        }

        // Single snapshot read of essential documents used for both DIA TMF completeness evaluation
        // and the readiness revision fingerprint so a concurrent sign-off cannot split them.
        List<AtlasEssentialDocumentRecord> documents = await db.EssentialDocumentRecords
            .AsNoTracking()
            .Where(d => d.TenantId == tenantKey && d.StudyKey == studyKey && d.SiteKey == siteKey)
            .OrderByDescending(d => d.FiledAtUtc)
            .ThenByDescending(d => d.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        AtlasFilingCompletenessReport completeness = AtlasDocumentService.EvaluateCompletenessFromRecords(
            tenantKey,
            studyKey,
            siteKey,
            [],
            cutoffUtc: null,
            documents,
            evaluatedAtUtc);

        bool hasVerifiedEssentialDocs = complianceComplete.HasValue
            ? (complianceComplete.Value && completeness.IsComplete)
            : completeness.IsComplete;

        string[] missingEssentialDocs = completeness.Items
            .Where(static i => i.Status is not ("SIGNED" or "PRESENT"))
            .Select(static i => string.IsNullOrWhiteSpace(i.ArtifactCode)
                ? i.ArtifactName
                : $"{i.ArtifactCode} ({i.ArtifactName})")
            .ToArray();

        string documentsFingerprint = documents.Count == 0
            ? $"0|complete={completeness.IsComplete}|present={completeness.PresentCount}"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{string.Join(",", documents.Select(static d => string.Create(CultureInfo.InvariantCulture, $"{d.Id:D}:{d.VersionIndex}:{d.Status}")))}|complete={completeness.IsComplete}|present={completeness.PresentCount}");

        List<AtlasDoaAssignmentRecord> assignments = await db.DoaAssignmentRecords
            .AsNoTracking()
            .Where(d => d.TenantId == tenantKey && d.StudyKey == studyKey && d.SiteKey == siteKey)
            .OrderByDescending(d => d.RecordedAtUtc)
            .ThenByDescending(d => d.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool hasActiveDoa = assignments.Count > 0
            && assignments
                .GroupBy(
                    static d => (
                        Actor: d.AssigneeActorId.ToUpperInvariant(),
                        Cap: d.Capability.ToUpperInvariant(),
                        Scope: (d.ScopeKey ?? string.Empty).ToUpperInvariant()))
                .Select(static g => g.OrderByDescending(static r => r.RecordedAtUtc).ThenByDescending(static r => r.Id).First())
                .Any(static latest => string.Equals(latest.Status, "Active", StringComparison.OrdinalIgnoreCase));

        string doaFingerprint = assignments.Count == 0
            ? "0"
            : string.Join(
                ",",
                assignments.Select(static a => string.Create(CultureInfo.InvariantCulture, $"{a.Id:D}:{a.VersionIndex}:{a.Status}")));

        return new ExternalReadinessSnapshot(
            hasVerifiedEssentialDocs,
            hasActiveDoa,
            complianceFingerprint,
            documentsFingerprint,
            doaFingerprint,
            missingEssentialDocs);
    }

    internal static string ComputeReadinessRevision(
        AtlasSiteGreenlightRecord record,
        ExternalReadinessSnapshot external)
    {
        string canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"id={record.Id:D}|v={record.VersionIndex}|st={record.Status}|gl={record.IsGreenlit}|cc={record.CountryCode}|sc={record.StudyCode ?? string.Empty}|si={record.SiteCode ?? string.Empty}|reg={record.RegulatoryApproved}|cta={record.ContractExecuted}|doc={record.EssentialDocumentsFiled}|doa={record.StaffDelegated}|trn={record.TrainingComplete}|sup={record.SupplyReady}|comp={external.ComplianceFingerprint}|docs={external.DocumentsFingerprint}|doas={external.DoaFingerprint}|hdoc={external.HasVerifiedEssentialDocuments}|hdoa={external.HasActiveDoa}");

        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"v{record.VersionIndex}-{Convert.ToHexStringLower(digest.AsSpan(0, 16))}");
    }

    internal static FacetVerificationResult EvaluateFacets(
        bool regulatoryApproved,
        bool contractExecuted,
        bool essentialDocumentsFiled,
        bool staffDelegated,
        bool trainingComplete,
        bool supplyReady,
        ExternalReadinessSnapshot external)
    {
        bool essentialDocsVerified = essentialDocumentsFiled && external.HasVerifiedEssentialDocuments;
        bool staffDelegatedVerified = staffDelegated && external.HasActiveDoa;

        int completedCount =
            (regulatoryApproved ? 1 : 0)
            + (contractExecuted ? 1 : 0)
            + (essentialDocsVerified ? 1 : 0)
            + (staffDelegatedVerified ? 1 : 0)
            + (trainingComplete ? 1 : 0)
            + (supplyReady ? 1 : 0);

        IReadOnlyList<string> unfulfilled = BuildUnfulfilledFacets(
            regulatoryApproved,
            contractExecuted,
            essentialDocsVerified,
            staffDelegatedVerified,
            trainingComplete,
            supplyReady,
            external.MissingEssentialDocuments);

        return new FacetVerificationResult(essentialDocsVerified, staffDelegatedVerified, completedCount, unfulfilled);
    }

    internal static IReadOnlyList<string> BuildUnfulfilledFacets(
        bool regulatoryApproved,
        bool contractExecuted,
        bool essentialDocumentsFiled,
        bool staffDelegated,
        bool trainingComplete,
        bool supplyReady,
        IReadOnlyList<string>? missingEssentialDocuments = null)
    {
        var unfulfilled = new List<string>();
        if (!regulatoryApproved)
        {
            unfulfilled.Add("RegulatoryApproved: IRB/IEC and regulatory approval is pending.");
        }

        if (!contractExecuted)
        {
            unfulfilled.Add("ContractExecuted: Clinical trial agreement and budget execution is pending.");
        }

        if (!essentialDocumentsFiled)
        {
            string missingDetail = missingEssentialDocuments is { Count: > 0 }
                ? $" Missing DIA TMF artifacts: {string.Join(", ", missingEssentialDocuments)}."
                : string.Empty;
            unfulfilled.Add($"EssentialDocumentsFiled: Verified eTMF/eISF essential documents are incomplete or missing.{missingDetail}");
        }

        if (!staffDelegated)
        {
            unfulfilled.Add("StaffDelegated: No active signed Delegation of Authority (DoA) assignment exists for this site.");
        }

        if (!trainingComplete)
        {
            unfulfilled.Add("TrainingComplete: Protocol and GCP staff training verification is pending.");
        }

        if (!supplyReady)
        {
            unfulfilled.Add("SupplyReady: Site operational and supply readiness is pending.");
        }

        return unfulfilled;
    }

    internal static SiteGreenlightStatus MapToStatus(
        AtlasSiteGreenlightRecord record,
        string readinessRevision,
        IReadOnlyList<string>? unfulfilledOverride = null,
        int? completedFacetCountOverride = null,
        string? statusOverride = null)
    {
        IReadOnlyList<string> unfulfilled = unfulfilledOverride ?? (record.IsGreenlit
            ? []
            : BuildUnfulfilledFacets(
                record.RegulatoryApproved,
                record.ContractExecuted,
                record.EssentialDocumentsFiled,
                record.StaffDelegated,
                record.TrainingComplete,
                record.SupplyReady));

        return new SiteGreenlightStatus(
            record.Id,
            record.TenantId,
            record.StudyKey,
            record.SiteKey,
            record.CountryCode,
            completedFacetCountOverride ?? record.CompletedFacetCount,
            record.IsGreenlit,
            statusOverride ?? record.Status,
            record.AuditBlockHash,
            record.EvaluatedAtUtc,
            record.StudyCode,
            record.SiteCode,
            record.GreenlightToken,
            record.CertifiedBy,
            record.CertifiedAtUtc,
            record.SignatureReceiptId,
            record.IsOverridden,
            unfulfilled,
            readinessRevision);
    }

    internal static string? NormalizeOptionalCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim();

    internal static void ValidateRequest(SiteGreenlightRequest request, bool requireExpectedRevision)
    {
        if (request.StudyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(request));
        }

        if (request.SiteKey.IsEmpty)
        {
            throw new ArgumentException("SiteKey must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.CountryCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        if (request.IsOverridden && string.IsNullOrWhiteSpace(request.OverrideJustification))
        {
            throw new ArgumentException("OverrideJustification is required when IsOverridden is true.", nameof(request));
        }

        if (requireExpectedRevision
            && (string.IsNullOrWhiteSpace(request.ExpectedReadinessRevision)
                || string.Equals(request.ExpectedReadinessRevision.Trim(), "*", StringComparison.Ordinal)))
        {
            throw new ArgumentException(
                "ExpectedReadinessRevision is required for greenlight certification and cannot be a wildcard.",
                nameof(request));
        }
    }

    internal static void EnsureValidCallerAndTenant(GxPCallerContext caller, ClinicalTenantId tenantKey)
    {
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Authenticated non-system actor identity is required.");
        }

        if (tenantKey.IsEmpty || caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the target site greenlight tenant.");
        }
    }
}
