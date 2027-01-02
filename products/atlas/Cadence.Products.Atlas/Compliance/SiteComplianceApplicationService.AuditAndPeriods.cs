using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel.Execution;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Atlas.Startup;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Compliance;

public sealed partial class SiteComplianceApplicationService
{
    private async Task RecordActivationPeriodsBatchAsync(
        IReadOnlyList<SiteComplianceCache> caches,
        IReadOnlySet<Guid> existingCacheIds,
        DateTimeOffset recordedAt,
        string actorId,
        string reasonForChange,
        CancellationToken cancellationToken)
    {
        if (caches.Count == 0)
        {
            return;
        }

        var periodsByCacheId = new Dictionary<Guid, List<SiteActivationPeriod>>();
        if (existingCacheIds.Count > 0)
        {
            List<Guid> ids = existingCacheIds.ToList();
            List<SiteActivationPeriod> existingPeriods = await db.SiteActivationPeriods
                .Where(p => ids.Contains(p.SiteComplianceCacheId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (SiteActivationPeriod period in existingPeriods)
            {
                if (!periodsByCacheId.TryGetValue(period.SiteComplianceCacheId, out List<SiteActivationPeriod>? list))
                {
                    list = [];
                    periodsByCacheId[period.SiteComplianceCacheId] = list;
                }

                list.Add(period);
            }
        }

        foreach (SiteComplianceCache cache in caches)
        {
            List<SiteActivationPeriod> activeOpenPeriods = periodsByCacheId.TryGetValue(cache.Id, out List<SiteActivationPeriod>? candidates)
                ? candidates.Where(p => p.RecordedPeriod.UpperBoundInfinite && p.ValidPeriod.UpperBoundInfinite).ToList()
                : [];

            DateTimeOffset recordedCutover = recordedAt;
            foreach (SiteActivationPeriod openPeriod in activeOpenPeriods)
            {
                var closed = AtlasBitemporalPeriodHelper.CloseRecordedAt(openPeriod.RecordedPeriod, recordedAt);
                openPeriod.RecordedPeriod = closed;
                if (closed.UpperBound > recordedCutover)
                {
                    recordedCutover = closed.UpperBound;
                }
            }

            var openRecorded = AtlasBitemporalPeriodHelper.CreateOpenPeriod(recordedCutover);

            foreach (SiteActivationPeriod prior in activeOpenPeriods.Where(p => p.ValidPeriod.LowerBound < recordedCutover))
            {
                var closedPrior = new SiteActivationPeriod
                {
                    TenantId = cache.TenantId,
                    SiteComplianceCacheId = prior.SiteComplianceCacheId,
                    StudyCode = prior.StudyCode,
                    SiteCode = prior.SiteCode,
                    Milestone = prior.Milestone,
                    IsComplete = prior.IsComplete,
                    MissingDocuments = prior.MissingDocuments.ToList(),
                    IsActivated = prior.IsActivated,
                    ActivatedAt = prior.ActivatedAt,
                    ActivatedBy = prior.ActivatedBy,
                    ValidPeriod = AtlasBitemporalPeriodHelper.CreateClosedPeriod(prior.ValidPeriod.LowerBound, recordedCutover),
                    RecordedPeriod = openRecorded,
                    CreatedAt = recordedAt.UtcDateTime,
                    CreatedBy = actorId,
                    ReasonForChange = prior.ReasonForChange,
                    VersionIndex = 1,
                };
                await db.SiteActivationPeriods.AddAsync(closedPrior, cancellationToken).ConfigureAwait(false);
            }

            var currentPeriod = new SiteActivationPeriod
            {
                TenantId = cache.TenantId,
                SiteComplianceCacheId = cache.Id,
                StudyCode = cache.StudyCode,
                SiteCode = cache.SiteCode,
                Milestone = cache.Milestone,
                IsComplete = cache.IsComplete,
                MissingDocuments = cache.MissingDocuments.ToList(),
                IsActivated = cache.IsActivated,
                ActivatedAt = cache.ActivatedAt,
                ActivatedBy = cache.ActivatedBy,
                ValidPeriod = AtlasBitemporalPeriodHelper.CreateOpenPeriod(recordedCutover),
                RecordedPeriod = openRecorded,
                CreatedAt = recordedAt.UtcDateTime,
                CreatedBy = actorId,
                ReasonForChange = reasonForChange,
                VersionIndex = 1,
            };
            await db.SiteActivationPeriods.AddAsync(currentPeriod, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RecordMerkleAuditAsync(
        GxPCallerContext caller,
        string action,
        string entityKey,
        string reasonForChange,
        string? changesJson,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (caller.TenantId.IsEmpty)
        {
            return;
        }

        string payloadJson = string.IsNullOrWhiteSpace(changesJson) ? "{}" : changesJson;
        GxPAuditChainEntry chainEntry = await auditService.StageAppendAsync(
            db,
            new GxPAuditEntryInput(
                caller.TenantId,
                caller.ActorId,
                action,
                SiteComplianceEntityName,
                entityKey,
                reasonForChange,
                payloadJson,
                now),
            cancellationToken).ConfigureAwait(false);

        if (auditService is not PostgresGxPMerkleAuditService<AtlasDbContext>)
        {
            var entry = new AuditLogEntry
            {
                Id = chainEntry.EntryId,
                EntityName = SiteComplianceEntityName,
                EntityId = entityKey,
                Action = action,
                Timestamp = AuditLogEntry.NormalizeTimestamp(chainEntry.OccurredAtUtc.UtcDateTime),
                UserId = caller.ActorId,
                ReasonForChange = reasonForChange,
                VersionIndex = 0,
                ChangesJson = payloadJson,
                PredecessorHash = chainEntry.PredecessorHash,
                BlockHash = chainEntry.BlockHash,
            };

            await db.AuditLogEntries.AddAsync(entry, cancellationToken).ConfigureAwait(false);
            db.Entry(entry).Property("TenantId").CurrentValue = caller.TenantId;
        }
    }

    private async Task<AtlasSiteGreenlightRecord?> FindGreenlightRecordAsync(
        ClinicalTenantId tenantId,
        string studyCode,
        string siteCode,
        CancellationToken cancellationToken)
    {
        AtlasSiteGreenlightRecord? byCode = await db.SiteGreenlightRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.TenantId == tenantId
                    && r.StudyCode == studyCode
                    && r.SiteCode == siteCode,
                cancellationToken)
            .ConfigureAwait(false);
        if (byCode is not null)
        {
            return byCode;
        }

        if (Guid.TryParse(studyCode, out Guid studyGuid) && Guid.TryParse(siteCode, out Guid siteGuid))
        {
            var studyKey = new ClinicalStudyId(studyGuid);
            var siteKey = new ClinicalSiteId(siteGuid);
            return await db.SiteGreenlightRecords
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    r => r.TenantId == tenantId
                        && r.StudyKey == studyKey
                        && r.SiteKey == siteKey,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return null;
    }

    private bool IsGreenlightCertifiedWithValidToken(
        AtlasSiteGreenlightRecord? greenlight,
        string studyCode,
        string siteCode,
        DateTimeOffset nowUtc)
    {
        if (greenlight is not { IsGreenlit: true } || string.IsNullOrWhiteSpace(greenlight.GreenlightToken))
        {
            return false;
        }

        if (configuration is null)
        {
            return true;
        }

        string? secret = configuration["GATEWAY_SECRET"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        string expectedSite = greenlight.SiteCode ?? siteCode;
        string expectedStudy = greenlight.StudyCode ?? studyCode;
        return AtlasGreenlightTokenService.VerifyToken(
            greenlight.GreenlightToken, expectedSite, expectedStudy, secret, nowUtc);
    }

    private static IReadOnlyList<string> BuildBlockedActivationFacets(
        bool etmfComplete,
        IReadOnlyList<string> missingDocuments,
        AtlasSiteGreenlightRecord? greenlight,
        bool greenlightCertified)
    {
        var facets = new List<string>();
        if (!etmfComplete)
        {
            string missingDetail = missingDocuments.Count > 0
                ? $"Missing eTMF artifacts: {string.Join(", ", missingDocuments)}."
                : "Site activation eTMF compliance is incomplete.";
            facets.Add($"EtmfCompliance: {missingDetail}");
        }

        if (!greenlightCertified)
        {
            if (greenlight is null)
            {
                facets.Add("GreenlightCertification: No certified 6-facet greenlight record exists for this site.");
            }
            else if (!greenlight.IsGreenlit)
            {
                facets.AddRange(AtlasSiteStartupService.BuildUnfulfilledFacets(
                    greenlight.RegulatoryApproved,
                    greenlight.ContractExecuted,
                    greenlight.EssentialDocumentsFiled,
                    greenlight.StaffDelegated,
                    greenlight.TrainingComplete,
                    greenlight.SupplyReady));
                facets.Add("GreenlightCertification: Site greenlight has not been certified with a 21 CFR Part 11 signature.");
            }
            else
            {
                facets.Add("GreenlightToken: Persisted greenlight token is missing, expired, or failed HMAC verification.");
            }
        }

        return facets;
    }

    public async Task<SiteActivationReadinessResponse> VerifyActivationReadinessAsync(
        ClinicalTenantId tenantKey,
        string studyKey,
        string siteKey,
        string? studyCode,
        string? siteCode,
        CancellationToken cancellationToken)
    {
        if (tenantKey.IsEmpty || string.IsNullOrWhiteSpace(studyKey) || string.IsNullOrWhiteSpace(siteKey))
        {
            return new SiteActivationReadinessResponse(
                IsEligible: false,
                EtmfComplete: false,
                GreenlightCertified: false,
                UnfulfilledFacets: ["Scope: Tenant, study, and site identifiers are required."],
                Reason: "Tenant, study, and site identifiers are required to verify site activation readiness.");
        }

        string primaryStudy = !string.IsNullOrWhiteSpace(studyCode) ? studyCode.Trim() : studyKey.Trim();
        string primarySite = !string.IsNullOrWhiteSpace(siteCode) ? siteCode.Trim() : siteKey.Trim();

        SiteComplianceCache? gate = await FindComplianceCacheAsync(
            tenantKey, primaryStudy, primarySite, studyKey.Trim(), siteKey.Trim(), cancellationToken).ConfigureAwait(false);
        AtlasSiteGreenlightRecord? greenlight = await FindGreenlightRecordAsync(
            tenantKey, primaryStudy, primarySite, cancellationToken).ConfigureAwait(false);
        if (greenlight is null
            && (!string.Equals(primaryStudy, studyKey.Trim(), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(primarySite, siteKey.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            greenlight = await FindGreenlightRecordAsync(
                tenantKey, studyKey.Trim(), siteKey.Trim(), cancellationToken).ConfigureAwait(false);
        }

        DateTimeOffset now = clock.UtcNow;
        bool etmfComplete = gate is { IsComplete: true };
        bool greenlightCertified = IsGreenlightCertifiedWithValidToken(greenlight, primaryStudy, primarySite, now);
        if (etmfComplete && greenlightCertified)
        {
            return new SiteActivationReadinessResponse(
                IsEligible: true,
                EtmfComplete: true,
                GreenlightCertified: true,
                UnfulfilledFacets: []);
        }

        IReadOnlyList<string> missingDocuments = gate?.MissingDocuments ?? Array.Empty<string>();
        IReadOnlyList<string> unfulfilledFacets = BuildBlockedActivationFacets(
            etmfComplete, missingDocuments, greenlight, greenlightCertified);
        string reason = (etmfComplete, greenlightCertified) switch
        {
            (false, false) => $"Site {primarySite} is missing both required eTMF compliance documents and certified 6-facet greenlight approval.",
            (false, true) => $"Site {primarySite} is missing required eTMF compliance documents and cannot be activated.",
            _ => $"Site {primarySite} does not hold a valid Part 11 certified 6-facet greenlight record and cannot be activated.",
        };
        return new SiteActivationReadinessResponse(
            IsEligible: false,
            EtmfComplete: etmfComplete,
            GreenlightCertified: greenlightCertified,
            UnfulfilledFacets: unfulfilledFacets,
            Reason: reason);
    }

    private async Task<SiteComplianceCache?> FindComplianceCacheAsync(
        ClinicalTenantId tenantId,
        string primaryStudy,
        string primarySite,
        string fallbackStudy,
        string fallbackSite,
        CancellationToken cancellationToken)
    {
        var primaryStudyCode = new AtlasStudyCode(primaryStudy);
        var primarySiteCode = new AtlasSiteCode(primarySite);
        SiteComplianceCache? found = await db.SiteComplianceCaches
            .AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.TenantId == tenantId
                    && c.StudyCode == primaryStudyCode
                    && c.SiteCode == primarySiteCode
                    && c.Milestone == SiteActivationMilestone,
                cancellationToken)
            .ConfigureAwait(false);
        if (found is not null
            || (string.Equals(primaryStudy, fallbackStudy, StringComparison.OrdinalIgnoreCase)
                && string.Equals(primarySite, fallbackSite, StringComparison.OrdinalIgnoreCase)))
        {
            return found;
        }

        var fallbackStudyCode = new AtlasStudyCode(fallbackStudy);
        var fallbackSiteCode = new AtlasSiteCode(fallbackSite);
        return await db.SiteComplianceCaches
            .AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.TenantId == tenantId
                    && c.StudyCode == fallbackStudyCode
                    && c.SiteCode == fallbackSiteCode
                    && c.Milestone == SiteActivationMilestone,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Result<bool>> RecordPropagationBlockedAsync(
        GxPCallerContext caller,
        string siteKey,
        string studyKey,
        string trimmedReason,
        SiteActivationPropagationResult propagation,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string errorCode = string.IsNullOrWhiteSpace(propagation.ErrorCode)
            ? "KERNEL_ACTIVATION_REJECTED"
            : propagation.ErrorCode;
        string errorDetail = string.IsNullOrWhiteSpace(propagation.ErrorMessage)
            ? $"Core Kernel rejected activation for site '{siteKey}' in study '{studyKey}'."
            : propagation.ErrorMessage;
        string blockedJson = JsonSerializer.Serialize(new
        {
            site_key = siteKey,
            study_key = studyKey,
            kernel_error_code = errorCode,
            kernel_error_detail = errorDetail,
        });

        await RecordMerkleAuditAsync(
            caller,
            "BLOCKED_ACTIVATION",
            siteKey,
            trimmedReason,
            blockedJson,
            now,
            cancellationToken).ConfigureAwait(false);

        return propagation.StatusCode switch
        {
            404 => DomainError.NotFound(errorCode, errorDetail),
            403 => DomainError.Forbidden(errorCode, errorDetail),
            422 => DomainError.Validation(errorCode, errorDetail),
            _ => DomainError.Conflict(errorCode, errorDetail),
        };
    }

    private static void ValidateCaller(GxPCallerContext caller, string reasonForChange)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Authenticated non-system actor identity is required.");
        }

        if (caller.TenantId.IsEmpty)
        {
            throw new UnauthorizedAccessException("Authenticated tenant scope is required.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);
    }
}
