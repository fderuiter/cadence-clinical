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
using Cadence.Products.Atlas.Delegation;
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
    IGxPClinicalWriteLock writeLock,
    IGxPScopeGuard scopeGuard) : IAtlasMonitoringService
{
    private readonly AtlasDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AtlasDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));
    private readonly IGxPScopeGuard _scopeGuard = scopeGuard ?? throw new ArgumentNullException(nameof(scopeGuard));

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

        EnsureCanAccessStudyAndSite(caller, request.StudyKey, request.SiteKey);
        await EnsureScopeWritableAsync(request.StudyKey, request.SiteKey, cancellationToken).ConfigureAwait(false);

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
        string verifiedSignerDisplayName,
        string signatureReceiptId,
        long? expectedVersionIndex = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(findings);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, tenantKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedSignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(signatureReceiptId);

        string trimmedReason = reasonForChange.Trim();
        string trimmedSigner = verifiedSignerDisplayName.Trim();
        string trimmedReceiptId = signatureReceiptId.Trim();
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

            EnsureCanAccessStudyAndSite(caller, existing.StudyKey, existing.SiteKey);
            await EnsureScopeWritableAsync(existing.StudyKey, existing.SiteKey, ct).ConfigureAwait(false);

            if (string.Equals(existing.Status, "Reported", StringComparison.OrdinalIgnoreCase))
            {
                throw new AtlasMonitoringReportAlreadyFiledException(
                    $"Monitoring visit '{visitId:D}' has already been reported and cannot be overwritten.");
            }

            if (expectedVersionIndex is { } version and > 0 && existing.VersionIndex != version)
            {
                throw new AtlasMonitoringVisitVersionConflictException(
                    $"Monitoring visit '{visitId:D}' is at version {existing.VersionIndex}, not expected version {version}.");
            }

            string payloadJson = JsonSerializer.Serialize(new
            {
                visit_id = visitId,
                study_key = existing.StudyKey.Value,
                site_key = existing.SiteKey.Value,
                status = "Reported",
                completed_at_utc = completedAtUtc,
                reported_by = trimmedSigner,
                signature_receipt_id = trimmedReceiptId,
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
            existing.ReportedBy = trimmedSigner;
            existing.SignatureReceiptId = trimmedReceiptId;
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

    private void EnsureCanAccessStudyAndSite(GxPCallerContext caller, ClinicalStudyId studyKey, ClinicalSiteId siteKey)
    {
        if (!_scopeGuard.CanAccessStudy(caller, studyKey.Value.ToString("D"))
            || !_scopeGuard.CanAccessSite(caller, siteKey.Value.ToString("D")))
        {
            throw new UnauthorizedAccessException("Caller does not hold scope for the target monitoring study or site.");
        }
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
                $"Clinical scope for study '{studyKey}' / site '{siteKey}' is Frozen, Locked, or unavailable for monitoring mutations.");
        }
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
            record.AuditBlockHash,
            record.ReportedBy,
            record.SignatureReceiptId);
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
