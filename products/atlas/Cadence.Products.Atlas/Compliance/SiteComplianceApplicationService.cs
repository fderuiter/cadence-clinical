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
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Atlas.Startup;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Cadence.Products.Atlas.Compliance;

/// <summary>
/// Atlas application service for eTMF completeness webhook updates, site activation gates,
/// and bitemporal compliance queries backed by <see cref="AtlasDbContext"/>.
/// @req:PRD-SUB-001
/// </summary>
public sealed partial class SiteComplianceApplicationService(
    AtlasDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    IConfiguration? configuration = null,
    IGxPClinicalWriteLock? writeLock = null) : IAtlasSiteComplianceService
{
    private const string SiteComplianceEntityName = nameof(SiteComplianceCache);
    private const string SiteActivationMilestone = "SITE_ACTIVATION";

    public async Task<Result<bool>> ApplyEtmfWebhookAsync(
        GxPCallerContext caller,
        EtmfCompletenessWebhookPayload payload,
        string reasonForChange,
        CancellationToken cancellationToken)
    {
        ValidateCaller(caller, reasonForChange);
        ArgumentNullException.ThrowIfNull(payload);

        if (writeLock is not null
            && !await writeLock.IsWritableAsync(payload.StudyKey, payload.SiteKey, null, cancellationToken).ConfigureAwait(false))
        {
            return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{payload.StudyKey}' is locked.");
        }

        var studyCode = new AtlasStudyCode(payload.StudyKey);
        AtlasSiteCode? siteCode = payload.SiteKey is null ? null : new AtlasSiteCode(payload.SiteKey);
        IReadOnlyList<string> missingDocuments = payload.MissingArtifacts ?? Array.Empty<string>();
        if (siteCode is not { } concreteSiteCode)
        {
            return true;
        }

        string trimmedReason = reasonForChange.Trim();
        DateTimeOffset now = clock.UtcNow;

        return await db.ExecuteGxPProductWriteAsync(async ct =>
        {
            SiteComplianceCache? existing = await db.SiteComplianceCaches
                .FirstOrDefaultAsync(
                    c => c.TenantId == caller.TenantId
                        && c.StudyCode == studyCode
                        && c.SiteCode == concreteSiteCode
                        && c.Milestone == payload.Milestone,
                    ct)
                .ConfigureAwait(false);

            SiteComplianceCache changed;
            if (existing is not null)
            {
                existing.ApplyWebhookUpdate(payload.IsComplete, missingDocuments);
                existing.ReasonForChange = trimmedReason;
                changed = existing;
            }
            else
            {
                changed = SiteComplianceCache.Create(
                    caller.TenantId, studyCode, concreteSiteCode, payload.Milestone, payload.IsComplete, missingDocuments);
                changed.CreatedAt = now.UtcDateTime;
                changed.CreatedBy = caller.ActorId;
                changed.ReasonForChange = trimmedReason;
                await db.SiteComplianceCaches.AddAsync(changed, ct).ConfigureAwait(false);
            }

            await RecordActivationPeriodsBatchAsync(
                [changed],
                existing is not null ? new HashSet<Guid> { changed.Id } : new HashSet<Guid>(),
                now,
                caller.ActorId,
                trimmedReason,
                ct).ConfigureAwait(false);

            string auditJson = JsonSerializer.Serialize(new
            {
                milestone = payload.Milestone,
                is_complete = payload.IsComplete,
                missing_documents = missingDocuments,
            });
            await AppendDbAuditEntryAsync(
                caller,
                "ETMF_COMPLIANCE_UPDATE",
                changed.Id.ToString("D"),
                trimmedReason,
                auditJson,
                now,
                ct).ConfigureAwait(false);
            RecordMerkleAudit(
                caller,
                "ETMF_COMPLIANCE_UPDATE",
                changed.Id.ToString("D"),
                trimmedReason,
                new { milestone = payload.Milestone, is_complete = payload.IsComplete, missing_documents = missingDocuments },
                now);

            return Result<bool>.Success(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<bool>> ApplyEtmfWebhookBatchAsync(
        GxPCallerContext caller,
        EtmfCompletenessBatchWebhookPayload payload,
        string reasonForChange,
        CancellationToken cancellationToken)
    {
        ValidateCaller(caller, reasonForChange);
        ArgumentNullException.ThrowIfNull(payload);

        IReadOnlyList<EtmfSiteCompletenessItem> items = payload.Sites ?? [];
        var normalizedOrder = new List<AtlasSiteCode>(items.Count);
        var latestBySite = new Dictionary<AtlasSiteCode, EtmfSiteCompletenessItem>(items.Count);
        foreach (EtmfSiteCompletenessItem item in items)
        {
            if (!latestBySite.ContainsKey(item.SiteKey))
            {
                normalizedOrder.Add(item.SiteKey);
            }

            latestBySite[item.SiteKey] = item;
        }

        if (normalizedOrder.Count == 0)
        {
            return true;
        }

        if (writeLock is not null)
        {
            string? singleSite = normalizedOrder.Count == 1 ? normalizedOrder[0].Value : null;
            if (!await writeLock.IsWritableAsync(payload.StudyKey.Value, singleSite, null, cancellationToken).ConfigureAwait(false))
            {
                return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{payload.StudyKey.Value}' is locked.");
            }
        }

        string trimmedReason = reasonForChange.Trim();
        DateTimeOffset now = clock.UtcNow;

        return await db.ExecuteGxPProductWriteAsync(async ct =>
        {
            List<SiteComplianceCache> existingRows = await db.SiteComplianceCaches
                .Where(c => c.TenantId == caller.TenantId
                    && c.StudyCode == payload.StudyKey
                    && c.Milestone == payload.Milestone
                    && normalizedOrder.Contains(c.SiteCode))
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var existingBySite = existingRows.ToDictionary(c => c.SiteCode);
            var changedCaches = new List<(SiteComplianceCache Cache, bool IsComplete, IReadOnlyList<string> MissingDocuments)>(normalizedOrder.Count);
            var existingModifiedIds = new HashSet<Guid>();

            foreach (AtlasSiteCode siteCode in normalizedOrder)
            {
                EtmfSiteCompletenessItem item = latestBySite[siteCode];
                IReadOnlyList<string> missingDocuments = item.MissingArtifacts ?? Array.Empty<string>();

                if (existingBySite.TryGetValue(siteCode, out SiteComplianceCache? existing))
                {
                    if (existing.IsComplete == item.IsComplete
                        && existing.MissingDocuments.SequenceEqual(missingDocuments, StringComparer.Ordinal))
                    {
                        continue;
                    }

                    existing.ApplyWebhookUpdate(item.IsComplete, missingDocuments);
                    existing.ReasonForChange = trimmedReason;
                    existingModifiedIds.Add(existing.Id);
                    changedCaches.Add((existing, item.IsComplete, missingDocuments));
                }
                else
                {
                    SiteComplianceCache created = SiteComplianceCache.Create(
                        caller.TenantId, payload.StudyKey, siteCode, payload.Milestone, item.IsComplete, missingDocuments);
                    created.CreatedAt = now.UtcDateTime;
                    created.CreatedBy = caller.ActorId;
                    created.ReasonForChange = trimmedReason;
                    await db.SiteComplianceCaches.AddAsync(created, ct).ConfigureAwait(false);
                    changedCaches.Add((created, item.IsComplete, missingDocuments));
                }
            }

            if (changedCaches.Count == 0)
            {
                return Result<bool>.Success(true);
            }

            await RecordActivationPeriodsBatchAsync(
                changedCaches.Select(x => x.Cache).ToList(),
                existingModifiedIds,
                now,
                caller.ActorId,
                trimmedReason,
                ct).ConfigureAwait(false);

            foreach (var (cache, isComplete, missingDocuments) in changedCaches)
            {
                string auditJson = JsonSerializer.Serialize(new
                {
                    milestone = payload.Milestone,
                    is_complete = isComplete,
                    missing_documents = missingDocuments,
                });
                await AppendDbAuditEntryAsync(
                    caller,
                    "ETMF_COMPLIANCE_UPDATE",
                    cache.Id.ToString("D"),
                    trimmedReason,
                    auditJson,
                    now,
                    ct).ConfigureAwait(false);
                RecordMerkleAudit(
                    caller,
                    "ETMF_COMPLIANCE_UPDATE",
                    cache.Id.ToString("D"),
                    trimmedReason,
                    new { milestone = payload.Milestone, is_complete = isComplete, missing_documents = missingDocuments },
                    now);
            }

            return Result<bool>.Success(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<bool>> ActivateSiteAsync(
        GxPCallerContext caller,
        string siteKey,
        SiteActivationRequest request,
        string reasonForChange,
        CancellationToken cancellationToken)
    {
        ValidateCaller(caller, reasonForChange);
        ArgumentNullException.ThrowIfNull(request);

        if (writeLock is not null
            && !await writeLock.IsWritableAsync(request.StudyKey, siteKey, null, cancellationToken).ConfigureAwait(false))
        {
            return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{request.StudyKey}' site '{siteKey}' is locked.");
        }

        var studyCode = new AtlasStudyCode(request.StudyKey);
        var siteCode = new AtlasSiteCode(siteKey);
        string trimmedReason = reasonForChange.Trim();
        DateTimeOffset now = clock.UtcNow;

        return await db.ExecuteGxPProductWriteAsync<Result<bool>>(async ct =>
        {
            SiteComplianceCache? gate = await db.SiteComplianceCaches
                .FirstOrDefaultAsync(
                    c => c.TenantId == caller.TenantId
                        && c.StudyCode == studyCode
                        && c.SiteCode == siteCode
                        && c.Milestone == SiteActivationMilestone,
                    ct)
                .ConfigureAwait(false);

            AtlasSiteGreenlightRecord? greenlight = await FindGreenlightRecordAsync(
                caller.TenantId, studyCode.Value, siteCode.Value, ct).ConfigureAwait(false);

            bool etmfComplete = gate is { IsComplete: true };
            bool greenlightCertified = IsGreenlightCertifiedWithValidToken(greenlight, studyCode.Value, siteCode.Value, now);

            if (gate is not { IsComplete: true } || !greenlightCertified)
            {
                IReadOnlyList<string> missingDocuments = gate?.MissingDocuments ?? Array.Empty<string>();
                IReadOnlyList<string> unfulfilledFacets = BuildBlockedActivationFacets(
                    etmfComplete, missingDocuments, greenlight, greenlightCertified);

                string blockedJson = JsonSerializer.Serialize(new
                {
                    site_key = siteKey,
                    study_key = request.StudyKey,
                    etmf_complete = etmfComplete,
                    greenlight_certified = greenlightCertified,
                    missing_documents = missingDocuments,
                    unfulfilled_facets = unfulfilledFacets,
                });

                await AppendDbAuditEntryAsync(
                    caller,
                    "BLOCKED_ACTIVATION",
                    siteKey,
                    trimmedReason,
                    changesJson: blockedJson,
                    now,
                    ct).ConfigureAwait(false);
                RecordMerkleAudit(
                    caller,
                    "BLOCKED_ACTIVATION",
                    siteKey,
                    trimmedReason,
                    new
                    {
                        site_key = siteKey,
                        study_key = request.StudyKey,
                        etmf_complete = etmfComplete,
                        greenlight_certified = greenlightCertified,
                        missing_documents = missingDocuments,
                        unfulfilled_facets = unfulfilledFacets,
                    },
                    now);

                var metadata = new Dictionary<string, object?>
                {
                    ["etmf_complete"] = etmfComplete,
                    ["greenlight_certified"] = greenlightCertified,
                    ["missing_documents"] = missingDocuments,
                    ["unfulfilled_facets"] = unfulfilledFacets,
                };

                string detail;
                if (!etmfComplete && !greenlightCertified)
                {
                    detail = $"Site {siteKey} is missing both required eTMF compliance documents and certified 6-facet greenlight approval.";
                }
                else if (!etmfComplete)
                {
                    detail = $"Site {siteKey} is missing required eTMF compliance documents and cannot be activated.";
                }
                else
                {
                    detail = $"Site {siteKey} does not hold a valid Part 11 certified 6-facet greenlight record and cannot be activated.";
                }

                return DomainError.Validation("BLOCKED_ACTIVATION", detail, metadata);
            }

            if (!gate.MarkActivated(now, caller.ActorId))
            {
                return true;
            }

            gate.ReasonForChange = trimmedReason;
            await RecordActivationPeriodsBatchAsync([gate], new HashSet<Guid> { gate.Id }, now, caller.ActorId, trimmedReason, ct)
                .ConfigureAwait(false);

            string activationJson = JsonSerializer.Serialize(new
            {
                site_key = siteKey,
                is_activated = true,
                activated_at = gate.ActivatedAt,
                activated_by = gate.ActivatedBy,
            });
            await AppendDbAuditEntryAsync(
                caller,
                "SITE_ACTIVATION",
                gate.Id.ToString("D"),
                trimmedReason,
                activationJson,
                now,
                ct).ConfigureAwait(false);
            RecordMerkleAudit(
                caller,
                "SITE_ACTIVATION",
                gate.Id.ToString("D"),
                trimmedReason,
                new { site_key = siteKey, is_activated = true, activated_at = gate.ActivatedAt, activated_by = gate.ActivatedBy },
                now);

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ComplianceStatusResponse> GetComplianceStatusAsync(
        ClinicalTenantId tenantKey,
        string siteKey,
        string studyKey,
        string milestone,
        CancellationToken cancellationToken)
    {
        var studyCode = new AtlasStudyCode(studyKey);
        var siteCode = new AtlasSiteCode(siteKey);

        SiteComplianceCache? cache = await db.SiteComplianceCaches
            .AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.TenantId == tenantKey
                    && c.StudyCode == studyCode
                    && c.SiteCode == siteCode
                    && c.Milestone == milestone,
                cancellationToken)
            .ConfigureAwait(false);

        return cache is null
            ? new ComplianceStatusResponse(studyCode, siteCode, milestone, false, Array.Empty<string>())
            : new ComplianceStatusResponse(
                cache.StudyCode,
                cache.SiteCode,
                cache.Milestone,
                cache.IsComplete,
                cache.MissingDocuments,
                cache.IsActivated,
                cache.ActivatedAt,
                cache.ActivatedBy);
    }

    public async Task<ComplianceStatusResponse> GetComplianceStatusAsOfAsync(
        ClinicalTenantId tenantKey,
        string siteKey,
        string studyKey,
        string milestone,
        DateTimeOffset validAt,
        DateTimeOffset knownAt,
        CancellationToken cancellationToken)
    {
        var studyCode = new AtlasStudyCode(studyKey);
        var siteCode = new AtlasSiteCode(siteKey);

        IQueryable<SiteActivationPeriod> query = db.SiteActivationPeriods
            .AsNoTracking()
            .Where(p => p.TenantId == tenantKey
                && p.StudyCode == studyCode
                && p.SiteCode == siteCode
                && p.Milestone == milestone);

        SiteActivationPeriod? period = await AtlasBitemporalPeriodHelper
            .QueryFirstAsOfAsync(query, db, validAt, knownAt, cancellationToken)
            .ConfigureAwait(false);

        return period is null
            ? new ComplianceStatusResponse(studyCode, siteCode, milestone, false, Array.Empty<string>())
            : new ComplianceStatusResponse(
                period.StudyCode,
                period.SiteCode,
                period.Milestone,
                period.IsComplete,
                period.MissingDocuments,
                period.IsActivated,
                period.ActivatedAt,
                period.ActivatedBy);
    }
}
