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
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Monitoring;

/// <summary>
/// Risk-based clinical monitoring visit scheduling, report filing, and findings tracking service
/// persisted in <see cref="AtlasDbContext"/>.
/// </summary>
public sealed class AtlasMonitoringService(
    AtlasDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<AtlasDbContext> auditService,
    IGxPClinicalWriteLock writeLock) : IAtlasMonitoringService
{
    private readonly AtlasDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AtlasDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));

    public async Task<MonitoringVisitSummary> ScheduleVisitAsync(
        GxPCallerContext caller,
        MonitoringVisitRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        if (request.StudyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(request));
        }

        if (request.SiteKey.IsEmpty)
        {
            throw new ArgumentException("SiteKey must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.VisitType);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.MonitorActorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        Guid visitId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string visitType = request.VisitType.Trim().ToUpperInvariant();
        string monitorActor = request.MonitorActorId.Trim();
        string trimmedReason = request.ReasonForChange.Trim();
        DateTimeOffset scheduledDateUtc = request.ScheduledDateUtc.ToUniversalTime();
        string[] findings = request.Findings is null
            ? []
            : request.Findings.Where(static f => !string.IsNullOrWhiteSpace(f)).Select(static f => f.Trim()).ToArray();
        string findingsJson = JsonSerializer.Serialize(findings);

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            await _writeLock.EnsureWritableOrThrowAsync(
                request.StudyKey.ToString(),
                request.SiteKey.ToString(),
                subjectCode: null,
                enrollmentId: null,
                ct).ConfigureAwait(false);

            string payloadJson = JsonSerializer.Serialize(new
            {
                visit_id = visitId,
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                visit_type = visitType,
                monitor_actor_id = monitorActor,
                scheduled_date_utc = scheduledDateUtc,
                findings_count = findings.Length,
            });

            GxPAuditChainEntry audit = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "SCHEDULE_MONITORING_VISIT",
                    "AtlasMonitoringVisitRecord",
                    visitId.ToString("D"),
                    trimmedReason,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AtlasMonitoringVisitRecord
            {
                Id = visitId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                SiteKey = request.SiteKey,
                VisitType = visitType,
                MonitorActorId = monitorActor,
                Status = "Scheduled",
                ScheduledDateUtc = scheduledDateUtc,
                CompletedAtUtc = null,
                FindingsJson = findingsJson,
                AuditBlockHash = audit.BlockHash,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = trimmedReason,
                VersionIndex = 1,
            };

            await _db.MonitoringVisitRecords.AddAsync(entity, ct).ConfigureAwait(false);
            return MapToSummary(entity, findings);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task<MonitoringVisitSummary> FileVisitReportAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        Guid visitId,
        IReadOnlyList<string> findings,
        string reasonForChange,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(findings);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, tenantKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);

        string trimmedReason = reasonForChange.Trim();
        string[] normalizedFindings = findings
            .Where(static f => !string.IsNullOrWhiteSpace(f))
            .Select(static f => f.Trim())
            .ToArray();
        string findingsJson = JsonSerializer.Serialize(normalizedFindings);
        DateTimeOffset completedAtUtc = _clock.UtcNow;

        return _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AtlasMonitoringVisitRecord? existing = await _db.MonitoringVisitRecords
                .FirstOrDefaultAsync(v => v.Id == visitId && v.TenantId == tenantKey, ct)
                .ConfigureAwait(false);

            if (existing is null)
            {
                throw new KeyNotFoundException($"Monitoring visit '{visitId:D}' was not found in the caller tenant scope.");
            }

            await _writeLock.EnsureWritableOrThrowAsync(
                existing.StudyKey.ToString(),
                existing.SiteKey.ToString(),
                subjectCode: null,
                enrollmentId: null,
                ct).ConfigureAwait(false);

            string payloadJson = JsonSerializer.Serialize(new
            {
                visit_id = visitId,
                status = "Reported",
                completed_at_utc = completedAtUtc,
                findings = normalizedFindings,
            });

            GxPAuditChainEntry audit = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    tenantKey,
                    caller.ActorId,
                    "FILE_MONITORING_REPORT",
                    "AtlasMonitoringVisitRecord",
                    visitId.ToString("D"),
                    trimmedReason,
                    payloadJson,
                    completedAtUtc),
                ct).ConfigureAwait(false);

            existing.Status = "Reported";
            existing.CompletedAtUtc = completedAtUtc;
            existing.FindingsJson = findingsJson;
            existing.AuditBlockHash = audit.BlockHash;
            existing.ReasonForChange = trimmedReason;
            existing.VersionIndex++;

            return MapToSummary(existing, normalizedFindings);
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<MonitoringVisitSummary>> ListVisitsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        IQueryable<AtlasMonitoringVisitRecord> query = _db.MonitoringVisitRecords
            .AsNoTracking()
            .Where(v => v.TenantId == tenantKey && v.StudyKey == studyKey);

        if (siteKey.HasValue)
        {
            ClinicalSiteId targetSite = siteKey.Value;
            query = query.Where(v => v.SiteKey == targetSite);
        }

        List<AtlasMonitoringVisitRecord> records = await query
            .OrderBy(static v => v.ScheduledDateUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(static r => MapToSummary(r)).ToArray();
    }

    private static MonitoringVisitSummary MapToSummary(
        AtlasMonitoringVisitRecord record,
        IReadOnlyList<string>? findingsOverride = null)
    {
        IReadOnlyList<string> findings = findingsOverride
            ?? JsonSerializer.Deserialize<string[]>(record.FindingsJson)
            ?? [];

        return new MonitoringVisitSummary(
            record.Id,
            record.TenantId,
            record.StudyKey,
            record.SiteKey,
            record.VisitType,
            record.MonitorActorId,
            record.Status,
            record.ScheduledDateUtc,
            record.CompletedAtUtc,
            findings,
            record.AuditBlockHash);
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
            throw new UnauthorizedAccessException("Caller tenant scope does not match the target monitoring tenant.");
        }
    }
}
