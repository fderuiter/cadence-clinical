using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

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

    private async Task AppendDbAuditEntryAsync(
        GxPCallerContext caller,
        string action,
        string entityId,
        string reasonForChange,
        string? changesJson,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string? predecessor = await db.AuditLogEntries
            .AsNoTracking()
            .Where(e => EF.Property<ClinicalTenantId>(e, "TenantId") == caller.TenantId && e.EntityName == SiteComplianceEntityName)
            .OrderByDescending(e => e.Timestamp)
            .ThenByDescending(e => e.Id)
            .Select(e => e.BlockHash)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        string prevHash = string.IsNullOrWhiteSpace(predecessor) ? "GENESIS" : predecessor;
        DateTime normalizedUtc = AuditLogEntry.NormalizeTimestamp(now.UtcDateTime);
        string blockHash = AuditLogEntry.ComputeBlockHash(
            SiteComplianceEntityName, entityId, action, normalizedUtc, caller.ActorId, 0, changesJson, prevHash);

        var entry = new AuditLogEntry
        {
            Id = Guid.CreateVersion7(),
            EntityName = SiteComplianceEntityName,
            EntityId = entityId,
            Action = action,
            Timestamp = normalizedUtc,
            UserId = caller.ActorId,
            ReasonForChange = reasonForChange,
            VersionIndex = 0,
            ChangesJson = changesJson,
            PredecessorHash = prevHash,
            BlockHash = blockHash,
        };

        await db.AuditLogEntries.AddAsync(entry, cancellationToken).ConfigureAwait(false);
        db.Entry(entry).Property("TenantId").CurrentValue = caller.TenantId;
    }

    private void RecordMerkleAudit(
        GxPCallerContext caller,
        string action,
        string entityKey,
        string reasonForChange,
        object? payload,
        DateTimeOffset now)
    {
        if (caller.TenantId.IsEmpty)
        {
            return;
        }

        string payloadJson = payload is null ? "{}" : JsonSerializer.Serialize(payload);
        auditService.Append(new GxPAuditEntryInput(
            caller.TenantId,
            caller.ActorId,
            action,
            SiteComplianceEntityName,
            entityKey,
            reasonForChange,
            payloadJson,
            now));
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
