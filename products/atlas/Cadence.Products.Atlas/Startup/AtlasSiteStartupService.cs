using System;
using System.Collections.Generic;
using System.Linq;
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
/// with server-side eTMF/DoA verification, Part 11 e-signature binding, HMAC-SHA256 token issuance, and Merkle audit.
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
        PersistGreenlightAsync(
            caller,
            request,
            certify: false,
            verifiedSignerDisplayName: null,
            signatureReceiptId: null,
            cancellationToken);

    public Task<SiteGreenlightStatus> CertifyGreenlightAsync(
        GxPCallerContext caller,
        SiteGreenlightRequest request,
        string verifiedSignerDisplayName,
        string signatureReceiptId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedSignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(signatureReceiptId);

        return PersistGreenlightAsync(
            caller,
            request,
            certify: true,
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

        return record is null ? null : MapToStatus(record);
    }

    private async Task<SiteGreenlightStatus> PersistGreenlightAsync(
        GxPCallerContext caller,
        SiteGreenlightRequest request,
        bool certify,
        string? verifiedSignerDisplayName,
        string? signatureReceiptId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        ValidateRequest(request);

        string normalizedCountry = request.CountryCode.Trim().ToUpperInvariant();
        string trimmedReason = request.ReasonForChange.Trim();
        string? studyCode = NormalizeOptionalCode(request.StudyCode);
        string? siteCode = NormalizeOptionalCode(request.SiteCode);
        DateTimeOffset nowUtc = _clock.UtcNow;

        FacetVerificationResult verified = await VerifyFacetsAsync(request, studyCode, siteCode, cancellationToken)
            .ConfigureAwait(false);

        bool canCertify = certify && (verified.CompletedCount == 6 || request.IsOverridden);
        string statusText;
        if (canCertify)
        {
            statusText = "Greenlit";
        }
        else if (verified.CompletedCount == 6)
        {
            statusText = "Ready";
        }
        else
        {
            statusText = "Pending";
        }

        string? greenlightToken = null;
        string? certifiedBy = null;
        DateTimeOffset? certifiedAtUtc = null;
        string? storedSignatureReceiptId = null;

        if (canCertify)
        {
            string secret = AtlasGreenlightTokenService.ResolveSecret(_configuration);
            long issuedAt = nowUtc.ToUnixTimeSeconds();
            long expiresAt = issuedAt + TokenLifetimeSeconds;
            string siteIdentifier = siteCode ?? request.SiteKey.Value.ToString("D");
            string studyIdentifier = studyCode ?? request.StudyKey.Value.ToString("D");

            greenlightToken = AtlasGreenlightTokenService.GenerateToken(
                siteIdentifier,
                studyIdentifier,
                normalizedCountry,
                verifiedSignerDisplayName!,
                secret,
                issuedAt,
                expiresAt,
                request.IsOverridden);
            certifiedBy = verifiedSignerDisplayName;
            certifiedAtUtc = nowUtc;
            storedSignatureReceiptId = signatureReceiptId;
        }

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AtlasSiteGreenlightRecord? existing = await _db.SiteGreenlightRecords
                .FirstOrDefaultAsync(
                    r => r.TenantId == request.TenantKey
                        && r.StudyKey == request.StudyKey
                        && r.SiteKey == request.SiteKey,
                    ct)
                .ConfigureAwait(false);

            Guid recordId = existing?.Id ?? Guid.CreateVersion7();

            string payloadJson = JsonSerializer.Serialize(new
            {
                greenlight_record_id = recordId,
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                study_code = studyCode,
                site_code = siteCode,
                country_code = normalizedCountry,
                completed_facet_count = verified.CompletedCount,
                is_greenlit = canCertify,
                status = statusText,
                certified_by = certifiedBy,
                signature_receipt_id = storedSignatureReceiptId,
                is_overridden = canCertify && request.IsOverridden,
                unfulfilled_facets = verified.UnfulfilledFacets,
            });

            GxPAuditChainEntry audit = await _auditService.AppendAsync(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                canCertify ? "CERTIFY_GREENLIGHT" : "EVALUATE_GREENLIGHT",
                "AtlasSiteGreenlightRecord",
                $"{request.StudyKey.Value:D}:{request.SiteKey.Value:D}",
                trimmedReason,
                payloadJson,
                nowUtc), ct).ConfigureAwait(false);

            AtlasSiteGreenlightRecord entity;
            if (existing is not null)
            {
                existing.CountryCode = normalizedCountry;
                existing.StudyCode = studyCode ?? existing.StudyCode;
                existing.SiteCode = siteCode ?? existing.SiteCode;
                existing.RegulatoryApproved = request.RegulatoryApproved;
                existing.ContractExecuted = request.ContractExecuted;
                existing.EssentialDocumentsFiled = verified.EssentialDocumentsFiled;
                existing.StaffDelegated = verified.StaffDelegated;
                existing.TrainingComplete = request.TrainingComplete;
                existing.SupplyReady = request.SupplyReady;
                existing.CompletedFacetCount = verified.CompletedCount;
                existing.IsGreenlit = canCertify;
                existing.Status = statusText;
                existing.GreenlightToken = greenlightToken;
                existing.CertifiedBy = certifiedBy;
                existing.CertifiedAtUtc = certifiedAtUtc;
                existing.SignatureReceiptId = storedSignatureReceiptId;
                existing.IsOverridden = canCertify && request.IsOverridden;
                existing.OverrideJustification = canCertify && request.IsOverridden ? request.OverrideJustification?.Trim() : null;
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
                    StudyCode = studyCode,
                    SiteCode = siteCode,
                    RegulatoryApproved = request.RegulatoryApproved,
                    ContractExecuted = request.ContractExecuted,
                    EssentialDocumentsFiled = verified.EssentialDocumentsFiled,
                    StaffDelegated = verified.StaffDelegated,
                    TrainingComplete = request.TrainingComplete,
                    SupplyReady = request.SupplyReady,
                    CompletedFacetCount = verified.CompletedCount,
                    IsGreenlit = canCertify,
                    Status = statusText,
                    GreenlightToken = greenlightToken,
                    CertifiedBy = certifiedBy,
                    CertifiedAtUtc = certifiedAtUtc,
                    SignatureReceiptId = storedSignatureReceiptId,
                    IsOverridden = canCertify && request.IsOverridden,
                    OverrideJustification = canCertify && request.IsOverridden ? request.OverrideJustification?.Trim() : null,
                    AuditBlockHash = audit.BlockHash,
                    EvaluatedAtUtc = nowUtc,
                    CreatedAt = nowUtc.UtcDateTime,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = trimmedReason,
                    VersionIndex = 1,
                };
                await _db.SiteGreenlightRecords.AddAsync(entity, ct).ConfigureAwait(false);
            }

            return MapToStatus(entity, canCertify ? [] : verified.UnfulfilledFacets);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<FacetVerificationResult> VerifyFacetsAsync(
        SiteGreenlightRequest request,
        string? studyCode,
        string? siteCode,
        CancellationToken cancellationToken)
    {
        bool hasVerifiedEssentialDocs = await HasVerifiedEssentialDocumentsAsync(
            request.TenantKey, request.StudyKey, request.SiteKey, studyCode, siteCode, cancellationToken)
            .ConfigureAwait(false);
        bool essentialDocsVerified = request.EssentialDocumentsFiled && hasVerifiedEssentialDocs;

        bool hasActiveDoa = await HasActiveDoaAssignmentAsync(
            request.TenantKey, request.StudyKey, request.SiteKey, cancellationToken)
            .ConfigureAwait(false);
        bool staffDelegatedVerified = request.StaffDelegated && hasActiveDoa;

        int completedCount =
            (request.RegulatoryApproved ? 1 : 0)
            + (request.ContractExecuted ? 1 : 0)
            + (essentialDocsVerified ? 1 : 0)
            + (staffDelegatedVerified ? 1 : 0)
            + (request.TrainingComplete ? 1 : 0)
            + (request.SupplyReady ? 1 : 0);

        IReadOnlyList<string> unfulfilled = BuildUnfulfilledFacets(
            request.RegulatoryApproved,
            request.ContractExecuted,
            essentialDocsVerified,
            staffDelegatedVerified,
            request.TrainingComplete,
            request.SupplyReady);

        return new FacetVerificationResult(essentialDocsVerified, staffDelegatedVerified, completedCount, unfulfilled);
    }

    private async Task<bool> HasVerifiedEssentialDocumentsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        string? studyCode,
        string? siteCode,
        CancellationToken cancellationToken)
    {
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
                return compliance.IsComplete;
            }
        }

        return await _db.EssentialDocumentRecords
            .AsNoTracking()
            .AnyAsync(
                d => d.TenantId == tenantKey && d.StudyKey == studyKey && d.SiteKey == siteKey,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<bool> HasActiveDoaAssignmentAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        CancellationToken cancellationToken)
    {
        List<AtlasDoaAssignmentRecord> assignments = await _db.DoaAssignmentRecords
            .AsNoTracking()
            .Where(d => d.TenantId == tenantKey && d.StudyKey == studyKey && d.SiteKey == siteKey)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (assignments.Count == 0)
        {
            return false;
        }

        return assignments
            .GroupBy(
                static d => (
                    Actor: d.AssigneeActorId.ToUpperInvariant(),
                    Cap: d.Capability.ToUpperInvariant(),
                    Scope: (d.ScopeKey ?? string.Empty).ToUpperInvariant()))
            .Select(static g => g.OrderByDescending(static r => r.RecordedAtUtc).ThenByDescending(static r => r.Id).First())
            .Any(static latest => string.Equals(latest.Status, "Active", StringComparison.OrdinalIgnoreCase));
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
        IReadOnlyList<string>? unfulfilledOverride = null)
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
            record.CompletedFacetCount,
            record.IsGreenlit,
            record.Status,
            record.AuditBlockHash,
            record.EvaluatedAtUtc,
            record.StudyCode,
            record.SiteCode,
            record.GreenlightToken,
            record.CertifiedBy,
            record.CertifiedAtUtc,
            record.SignatureReceiptId,
            record.IsOverridden,
            unfulfilled);
    }

    private static string? NormalizeOptionalCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim();

    private static void ValidateRequest(SiteGreenlightRequest request)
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

    private sealed record FacetVerificationResult(
        bool EssentialDocumentsFiled,
        bool StaffDelegated,
        int CompletedCount,
        IReadOnlyList<string> UnfulfilledFacets);
}
