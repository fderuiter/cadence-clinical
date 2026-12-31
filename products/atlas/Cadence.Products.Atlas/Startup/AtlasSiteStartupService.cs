using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;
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
    IConfiguration configuration,
    IGxPClinicalWriteLock writeLock) : IAtlasSiteStartupService
{
    private const long TokenLifetimeSeconds = 86400L * 365L;

    private readonly AtlasDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AtlasDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IConfiguration _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));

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

        AtlasGreenlightReadinessEvaluator.ExternalReadinessSnapshot external = await AtlasGreenlightReadinessEvaluator
            .LoadExternalReadinessSnapshotAsync(
                _db,
                record.TenantId,
                record.StudyKey,
                record.SiteKey,
                record.StudyCode,
                record.SiteCode,
                cancellationToken).ConfigureAwait(false);

        string readinessRevision = AtlasGreenlightReadinessEvaluator.ComputeReadinessRevision(record, external);

        if (record.IsGreenlit)
        {
            return AtlasGreenlightReadinessEvaluator.MapToStatus(record, readinessRevision);
        }

        AtlasGreenlightReadinessEvaluator.FacetVerificationResult liveVerified = AtlasGreenlightReadinessEvaluator.EvaluateFacets(
            record.RegulatoryApproved,
            record.ContractExecuted,
            essentialDocumentsFiled: external.HasVerifiedEssentialDocuments,
            staffDelegated: external.HasActiveDoa,
            record.TrainingComplete,
            record.SupplyReady,
            external);
        string liveStatus = liveVerified.CompletedCount == 6 ? "Ready" : "Pending";

        return AtlasGreenlightReadinessEvaluator.MapToStatus(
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

        AtlasGreenlightReadinessEvaluator.EnsureValidCallerAndTenant(caller, request.TenantKey);
        AtlasGreenlightReadinessEvaluator.ValidateRequest(request, requireExpectedRevision: false);
        await EnsureScopeWritableAsync(request.StudyKey, request.SiteKey, cancellationToken).ConfigureAwait(false);

        string normalizedCountry = request.CountryCode.Trim().ToUpperInvariant();
        string trimmedReason = request.ReasonForChange.Trim();
        string? studyCode = AtlasGreenlightReadinessEvaluator.NormalizeOptionalCode(request.StudyCode);
        string? siteCode = AtlasGreenlightReadinessEvaluator.NormalizeOptionalCode(request.SiteCode);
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

            AtlasGreenlightReadinessEvaluator.ExternalReadinessSnapshot external = await AtlasGreenlightReadinessEvaluator
                .LoadExternalReadinessSnapshotAsync(
                    _db,
                    request.TenantKey,
                    request.StudyKey,
                    request.SiteKey,
                    effectiveStudyCode,
                    effectiveSiteCode,
                    ct).ConfigureAwait(false);

            AtlasGreenlightReadinessEvaluator.FacetVerificationResult verified = AtlasGreenlightReadinessEvaluator.EvaluateFacets(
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

            GxPAuditChainEntry audit = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "EVALUATE_GREENLIGHT",
                    "AtlasSiteGreenlightRecord",
                    $"{request.StudyKey.Value:D}:{request.SiteKey.Value:D}",
                    trimmedReason,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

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

            string readinessRevision = AtlasGreenlightReadinessEvaluator.ComputeReadinessRevision(entity, external);
            return AtlasGreenlightReadinessEvaluator.MapToStatus(entity, readinessRevision, verified.UnfulfilledFacets);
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

        AtlasGreenlightReadinessEvaluator.EnsureValidCallerAndTenant(caller, request.TenantKey);
        AtlasGreenlightReadinessEvaluator.ValidateRequest(request, requireExpectedRevision: true);
        await EnsureScopeWritableAsync(request.StudyKey, request.SiteKey, cancellationToken).ConfigureAwait(false);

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

            AtlasGreenlightReadinessEvaluator.ExternalReadinessSnapshot external = await AtlasGreenlightReadinessEvaluator
                .LoadExternalReadinessSnapshotAsync(
                    _db,
                    existing.TenantId,
                    existing.StudyKey,
                    existing.SiteKey,
                    existing.StudyCode,
                    existing.SiteCode,
                    ct).ConfigureAwait(false);

            string currentRevision = AtlasGreenlightReadinessEvaluator.ComputeReadinessRevision(existing, external);
            if (!string.Equals(currentRevision, expectedRevision, StringComparison.Ordinal))
            {
                throw new AtlasGreenlightRevisionConflictException(expectedRevision, currentRevision);
            }

            // Certify strictly against the persisted record's reviewed manual facets and live server-verified eTMF/DoA state,
            // never trusting stale client-reasserted booleans.
            AtlasGreenlightReadinessEvaluator.FacetVerificationResult verified = AtlasGreenlightReadinessEvaluator.EvaluateFacets(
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
                return AtlasGreenlightReadinessEvaluator.MapToStatus(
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

            GxPAuditChainEntry audit = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    existing.TenantId,
                    caller.ActorId,
                    "CERTIFY_GREENLIGHT",
                    "AtlasSiteGreenlightRecord",
                    $"{existing.StudyKey.Value:D}:{existing.SiteKey.Value:D}",
                    trimmedReason,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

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

            string nextRevision = AtlasGreenlightReadinessEvaluator.ComputeReadinessRevision(existing, external);
            return AtlasGreenlightReadinessEvaluator.MapToStatus(existing, nextRevision, []);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureScopeWritableAsync(
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        CancellationToken cancellationToken)
    {
        bool writable = await _writeLock
            .IsWritableAsync(studyKey.Value.ToString("D"), siteKey.Value.ToString("D"), subjectCode: null, cancellationToken)
            .ConfigureAwait(false);
        if (!writable)
        {
            throw new AtlasClinicalScopeLockedException(
                $"Clinical scope for study '{studyKey}' / site '{siteKey}' is Frozen, Locked, or unavailable for site startup greenlight mutations.");
        }
    }

    internal static IReadOnlyList<string> BuildUnfulfilledFacets(
        bool regulatoryApproved,
        bool contractExecuted,
        bool essentialDocumentsFiled,
        bool staffDelegated,
        bool trainingComplete,
        bool supplyReady) =>
        AtlasGreenlightReadinessEvaluator.BuildUnfulfilledFacets(
            regulatoryApproved,
            contractExecuted,
            essentialDocumentsFiled,
            staffDelegated,
            trainingComplete,
            supplyReady);
}
