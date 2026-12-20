using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Compliance;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Cadence.Products.Atlas.Startup;

/// <summary>
/// Evaluates and certifies 6-facet clinical site startup greenlight readiness in <see cref="AtlasDbContext"/>
/// with server-side eTMF/DoA verification, atomic readiness-revision optimistic concurrency, Part 11 e-signature binding,
/// HMAC-SHA256 token issuance, and Merkle audit.
/// </summary>
public sealed class AtlasSiteStartupService(
    AtlasDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<AtlasDbContext> auditService,
    IConfiguration configuration) : IAtlasSiteStartupService
{
    private const string SiteActivationMilestone = "SITE_ACTIVATION";
    private const long TokenLifetimeSeconds = 86400L * 365L;

    private readonly AtlasDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AtlasDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IConfiguration _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));

    public Task<SiteGreenlightStatus> EvaluateGreenlightAsync(
        GxPCallerContext caller,
        SiteGreenlightRequest request,
        CancellationToken cancellationToken) =>
        EvaluateInternalAsync(caller, request, cancellationToken);

    public Task<SiteGreenlightStatus> CertifyGreenlightAsync(
        GxPCallerContext caller,
        SiteGreenlightRequest request,
        string verifiedSignerDisplayName,
        string signatureReceiptId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedSignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(signatureReceiptId);

        return CertifyInternalAsync(
            caller,
            request,
            verifiedSignerDisplayName.Trim(),
            signatureReceiptId.Trim(),
            cancellationToken);
    }

    public async Task<SiteGreenlightStatus?> GetGreenlightStatusAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty || siteKey.IsEmpty)
        {
            return null;
        }

        AtlasSiteGreenlightRecord? record = await _db.SiteGreenlightRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.TenantId == tenantKey && r.StudyKey == studyKey && r.SiteKey == siteKey,
                cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            return null;
        }

        ExternalReadinessSnapshot external = await LoadExternalReadinessSnapshotAsync(
            record.TenantId,
            record.StudyKey,
            record.SiteKey,
            record.StudyCode,
            record.SiteCode,
            cancellationToken).ConfigureAwait(false);

        string readinessRevision = ComputeReadinessRevision(record, external);

        if (record.IsGreenlit)
        {
            return MapToStatus(record, readinessRevision);
        }

        FacetVerificationResult liveVerified = EvaluateFacets(
            record.RegulatoryApproved,
            record.ContractExecuted,
            essentialDocumentsFiled: external.HasVerifiedEssentialDocuments,
            staffDelegated: external.HasActiveDoa,
            record.TrainingComplete,
            record.SupplyReady,
            external);
        string liveStatus = liveVerified.CompletedCount == 6 ? "Ready" : "Pending";

        return MapToStatus(
            record,
            readinessRevision,
            unfulfilledOverride: liveVerified.UnfulfilledFacets,
            completedFacetCountOverride: liveVerified.CompletedCount,
            statusOverride: liveStatus);
    }

    private async Task<SiteGreenlightStatus> EvaluateInternalAsync(
        GxPCallerContext caller,
        SiteGreenlightRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        ValidateRequest(request, requireExpectedRevision: false);

        string normalizedCountry = request.CountryCode.Trim().ToUpperInvariant();
        string trimmedReason = request.ReasonForChange.Trim();
        string? studyCode = NormalizeOptionalCode(request.StudyCode);
        string? siteCode = NormalizeOptionalCode(request.SiteCode);
        DateTimeOffset nowUtc = _clock.UtcNow;

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AtlasSiteGreenlightRecord? existing = await _db.SiteGreenlightRecords
                .FirstOrDefaultAsync(
                    r => r.TenantId == request.TenantKey
                        && r.StudyKey == request.StudyKey
                        && r.SiteKey == request.SiteKey,
                    ct)
                .ConfigureAwait(false);

            string? effectiveStudyCode = studyCode ?? existing?.StudyCode;
            string? effectiveSiteCode = siteCode ?? existing?.SiteCode;

            ExternalReadinessSnapshot external = await LoadExternalReadinessSnapshotAsync(
                request.TenantKey,
                request.StudyKey,
                request.SiteKey,
                effectiveStudyCode,
                effectiveSiteCode,
                ct).ConfigureAwait(false);

            FacetVerificationResult verified = EvaluateFacets(
                request.RegulatoryApproved,
                request.ContractExecuted,
                request.EssentialDocumentsFiled,
                request.StaffDelegated,
                request.TrainingComplete,
                request.SupplyReady,
                external);

            string statusText = verified.CompletedCount == 6 ? "Ready" : "Pending";
            Guid recordId = existing?.Id ?? Guid.CreateVersion7();

            string payloadJson = JsonSerializer.Serialize(new
            {
                greenlight_record_id = recordId,
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                study_code = effectiveStudyCode,
                site_code = effectiveSiteCode,
                country_code = normalizedCountry,
                completed_facet_count = verified.CompletedCount,
                is_greenlit = false,
                status = statusText,
                certified_by = (string?)null,
                signature_receipt_id = (string?)null,
                is_overridden = false,
                unfulfilled_facets = verified.UnfulfilledFacets,
            });

            GxPAuditChainEntry audit = await _auditService.AppendAsync(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "EVALUATE_GREENLIGHT",
                "AtlasSiteGreenlightRecord",
                $"{request.StudyKey.Value:D}:{request.SiteKey.Value:D}",
                trimmedReason,
                payloadJson,
                nowUtc), ct).ConfigureAwait(false);

            AtlasSiteGreenlightRecord entity;
            if (existing is not null)
            {
                existing.CountryCode = normalizedCountry;
                existing.StudyCode = effectiveStudyCode;
                existing.SiteCode = effectiveSiteCode;
                existing.RegulatoryApproved = request.RegulatoryApproved;
                existing.ContractExecuted = request.ContractExecuted;
                existing.EssentialDocumentsFiled = verified.EssentialDocumentsFiled;
                existing.StaffDelegated = verified.StaffDelegated;
                existing.TrainingComplete = request.TrainingComplete;
                existing.SupplyReady = request.SupplyReady;
                existing.CompletedFacetCount = verified.CompletedCount;
                existing.IsGreenlit = false;
                existing.Status = statusText;
                existing.GreenlightToken = null;
                existing.CertifiedBy = null;
                existing.CertifiedAtUtc = null;
                existing.SignatureReceiptId = null;
                existing.IsOverridden = false;
                existing.OverrideJustification = null;
                existing.AuditBlockHash = audit.BlockHash;
                existing.EvaluatedAtUtc = nowUtc;
                existing.ReasonForChange = trimmedReason;
                existing.VersionIndex++;
                entity = existing;
            }
            else
            {
                entity = new AtlasSiteGreenlightRecord
                {
                    Id = recordId,
                    TenantId = request.TenantKey,
                    StudyKey = request.StudyKey,
                    SiteKey = request.SiteKey,
                    CountryCode = normalizedCountry,
                    StudyCode = effectiveStudyCode,
                    SiteCode = effectiveSiteCode,
                    RegulatoryApproved = request.RegulatoryApproved,
                    ContractExecuted = request.ContractExecuted,
                    EssentialDocumentsFiled = verified.EssentialDocumentsFiled,
                    StaffDelegated = verified.StaffDelegated,
                    TrainingComplete = request.TrainingComplete,
                    SupplyReady = request.SupplyReady,
                    CompletedFacetCount = verified.CompletedCount,
                    IsGreenlit = false,
                    Status = statusText,
                    GreenlightToken = null,
                    CertifiedBy = null,
                    CertifiedAtUtc = null,
                    SignatureReceiptId = null,
                    IsOverridden = false,
                    OverrideJustification = null,
                    AuditBlockHash = audit.BlockHash,
                    EvaluatedAtUtc = nowUtc,
                    CreatedAt = nowUtc.UtcDateTime,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = trimmedReason,
                    VersionIndex = 1,
                };
                await _db.SiteGreenlightRecords.AddAsync(entity, ct).ConfigureAwait(false);
            }

            string readinessRevision = ComputeReadinessRevision(entity, external);
            return MapToStatus(entity, readinessRevision, verified.UnfulfilledFacets);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SiteGreenlightStatus> CertifyInternalAsync(
        GxPCallerContext caller,
        SiteGreenlightRequest request,
        string verifiedSignerDisplayName,
        string signatureReceiptId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        ValidateRequest(request, requireExpectedRevision: true);

        string expectedRevision = request.ExpectedReadinessRevision!.Trim();
        string trimmedReason = request.ReasonForChange.Trim();
        DateTimeOffset nowUtc = _clock.UtcNow;

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AtlasSiteGreenlightRecord? existing = await _db.SiteGreenlightRecords
                .FirstOrDefaultAsync(
                    r => r.TenantId == request.TenantKey
                        && r.StudyKey == request.StudyKey
                        && r.SiteKey == request.SiteKey,
                    ct)
                .ConfigureAwait(false);

            if (existing is null)
            {
                throw new AtlasGreenlightRevisionConflictException(expectedRevision, currentRevision: null);
            }

            ExternalReadinessSnapshot external = await LoadExternalReadinessSnapshotAsync(
                existing.TenantId,
                existing.StudyKey,
                existing.SiteKey,
                existing.StudyCode,
                existing.SiteCode,
                ct).ConfigureAwait(false);

            string currentRevision = ComputeReadinessRevision(existing, external);
            if (!string.Equals(currentRevision, expectedRevision, StringComparison.Ordinal))
            {
                throw new AtlasGreenlightRevisionConflictException(expectedRevision, currentRevision);
            }

            // Certify strictly against the persisted record's reviewed manual facets and live server-verified eTMF/DoA state,
            // never trusting stale client-reasserted booleans.
            FacetVerificationResult verified = EvaluateFacets(
                existing.RegulatoryApproved,
                existing.ContractExecuted,
                essentialDocumentsFiled: external.HasVerifiedEssentialDocuments,
                staffDelegated: external.HasActiveDoa,
                existing.TrainingComplete,
                existing.SupplyReady,
                external);

            bool canCertify = verified.CompletedCount == 6 || request.IsOverridden;
            if (!canCertify)
            {
                return MapToStatus(
                    existing,
                    currentRevision,
                    unfulfilledOverride: verified.UnfulfilledFacets,
                    completedFacetCountOverride: verified.CompletedCount,
                    statusOverride: "Pending");
            }

            string normalizedCountry = existing.CountryCode;
            string? studyCode = existing.StudyCode;
            string? siteCode = existing.SiteCode;
            string secret = AtlasGreenlightTokenService.ResolveSecret(_configuration);
            long issuedAt = nowUtc.ToUnixTimeSeconds();
            long expiresAt = issuedAt + TokenLifetimeSeconds;
            string siteIdentifier = siteCode ?? existing.SiteKey.Value.ToString("D");
            string studyIdentifier = studyCode ?? existing.StudyKey.Value.ToString("D");

            string greenlightToken = AtlasGreenlightTokenService.GenerateToken(
                siteIdentifier,
                studyIdentifier,
                normalizedCountry,
                verifiedSignerDisplayName,
                secret,
                issuedAt,
                expiresAt,
                request.IsOverridden);

            string payloadJson = JsonSerializer.Serialize(new
            {
                greenlight_record_id = existing.Id,
                study_key = existing.StudyKey.Value,
                site_key = existing.SiteKey.Value,
                study_code = studyCode,
                site_code = siteCode,
                country_code = normalizedCountry,
                expected_readiness_revision = expectedRevision,
                completed_facet_count = verified.CompletedCount,
                is_greenlit = true,
                status = "Greenlit",
                certified_by = verifiedSignerDisplayName,
                signature_receipt_id = signatureReceiptId,
                is_overridden = request.IsOverridden,
                unfulfilled_facets = Array.Empty<string>(),
            });

            GxPAuditChainEntry audit = await _auditService.AppendAsync(new GxPAuditEntryInput(
                existing.TenantId,
                caller.ActorId,
                "CERTIFY_GREENLIGHT",
                "AtlasSiteGreenlightRecord",
                $"{existing.StudyKey.Value:D}:{existing.SiteKey.Value:D}",
                trimmedReason,
                payloadJson,
                nowUtc), ct).ConfigureAwait(false);

            existing.EssentialDocumentsFiled = verified.EssentialDocumentsFiled;
            existing.StaffDelegated = verified.StaffDelegated;
            existing.CompletedFacetCount = verified.CompletedCount;
            existing.IsGreenlit = true;
            existing.Status = "Greenlit";
            existing.GreenlightToken = greenlightToken;
            existing.CertifiedBy = verifiedSignerDisplayName;
            existing.CertifiedAtUtc = nowUtc;
            existing.SignatureReceiptId = signatureReceiptId;
            existing.IsOverridden = request.IsOverridden;
            existing.OverrideJustification = request.IsOverridden ? request.OverrideJustification?.Trim() : null;
            existing.AuditBlockHash = audit.BlockHash;
            existing.EvaluatedAtUtc = nowUtc;
            existing.ReasonForChange = trimmedReason;
            existing.VersionIndex++;

            string nextRevision = ComputeReadinessRevision(existing, external);
            return MapToStatus(existing, nextRevision, []);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ExternalReadinessSnapshot> LoadExternalReadinessSnapshotAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        string? studyCode,
        string? siteCode,
        CancellationToken cancellationToken)
    {
        string complianceFingerprint = "none";
        bool? complianceComplete = null;

        if (studyCode is not null && siteCode is not null)
        {
            var typedStudyCode = new AtlasStudyCode(studyCode);
            var typedSiteCode = new AtlasSiteCode(siteCode);
            SiteComplianceCache? compliance = await _db.SiteComplianceCaches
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

        var documents = await _db.EssentialDocumentRecords
            .AsNoTracking()
            .Where(d => d.TenantId == tenantKey && d.StudyKey == studyKey && d.SiteKey == siteKey)
            .OrderByDescending(d => d.FiledAtUtc)
            .ThenByDescending(d => d.Id)
            .Select(d => new { d.Id, d.VersionIndex, d.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool hasVerifiedEssentialDocs = complianceComplete ?? documents.Count > 0;
        string documentsFingerprint = documents.Count == 0
            ? "0"
            : string.Join(
                ",",
                documents.Select(static d => string.Create(CultureInfo.InvariantCulture, $"{d.Id:D}:{d.VersionIndex}:{d.Status}")));

        List<AtlasDoaAssignmentRecord> assignments = await _db.DoaAssignmentRecords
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
            doaFingerprint);
    }

    private static string ComputeReadinessRevision(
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

    private static FacetVerificationResult EvaluateFacets(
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
            supplyReady);

        return new FacetVerificationResult(essentialDocsVerified, staffDelegatedVerified, completedCount, unfulfilled);
    }

    internal static IReadOnlyList<string> BuildUnfulfilledFacets(
        bool regulatoryApproved,
        bool contractExecuted,
        bool essentialDocumentsFiled,
        bool staffDelegated,
        bool trainingComplete,
        bool supplyReady)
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
            unfulfilled.Add("EssentialDocumentsFiled: Verified eTMF/eISF essential documents are incomplete or missing.");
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

    private static SiteGreenlightStatus MapToStatus(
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

    private static string? NormalizeOptionalCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim();

    private static void ValidateRequest(SiteGreenlightRequest request, bool requireExpectedRevision)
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

    private static void EnsureValidCallerAndTenant(GxPCallerContext caller, ClinicalTenantId tenantKey)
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

    private sealed record ExternalReadinessSnapshot(
        bool HasVerifiedEssentialDocuments,
        bool HasActiveDoa,
        string ComplianceFingerprint,
        string DocumentsFingerprint,
        string DoaFingerprint);

    private sealed record FacetVerificationResult(
        bool EssentialDocumentsFiled,
        bool StaffDelegated,
        int CompletedCount,
        IReadOnlyList<string> UnfulfilledFacets);
}
