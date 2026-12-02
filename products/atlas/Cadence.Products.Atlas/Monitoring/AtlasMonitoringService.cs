using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;

namespace Cadence.Products.Atlas.Monitoring;

/// <summary>
/// Risk-based clinical monitoring visit scheduling, report filing, and findings tracking service.
/// </summary>
public sealed class AtlasMonitoringService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IAtlasMonitoringService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly ConcurrentDictionary<Guid, MonitoringVisitSummary> _visits = new();

    public Task<MonitoringVisitSummary> ScheduleVisitAsync(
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
        string[] findings = request.Findings is null
            ? []
            : request.Findings.Where(static f => !string.IsNullOrWhiteSpace(f)).Select(static f => f.Trim()).ToArray();

        string payloadJson = JsonSerializer.Serialize(new
        {
            visit_id = visitId,
            study_key = request.StudyKey.Value,
            site_key = request.SiteKey.Value,
            visit_type = visitType,
            monitor_actor_id = monitorActor,
            scheduled_date_utc = request.ScheduledDateUtc,
            findings_count = findings.Length,
        });

        GxPAuditChainEntry audit = _auditService.Append(new GxPAuditEntryInput(
            request.TenantKey,
            caller.ActorId,
            "SCHEDULE_MONITORING_VISIT",
            "AtlasMonitoringVisitRecord",
            visitId.ToString("D"),
            request.ReasonForChange.Trim(),
            payloadJson,
            nowUtc));

        var summary = new MonitoringVisitSummary(
            visitId,
            request.TenantKey,
            request.StudyKey,
            request.SiteKey,
            visitType,
            monitorActor,
            "Scheduled",
            request.ScheduledDateUtc.ToUniversalTime(),
            null,
            findings,
            audit.BlockHash);

        _visits[visitId] = summary;
        return Task.FromResult(summary);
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

        if (!_visits.TryGetValue(visitId, out MonitoringVisitSummary? existing) || existing.TenantKey != tenantKey)
        {
            throw new KeyNotFoundException($"Monitoring visit '{visitId:D}' was not found in the caller tenant scope.");
        }

        DateTimeOffset completedAtUtc = _clock.UtcNow;
        string[] normalizedFindings = findings
            .Where(static f => !string.IsNullOrWhiteSpace(f))
            .Select(static f => f.Trim())
            .ToArray();

        string payloadJson = JsonSerializer.Serialize(new
        {
            visit_id = visitId,
            status = "Reported",
            completed_at_utc = completedAtUtc,
            findings = normalizedFindings,
        });

        GxPAuditChainEntry audit = _auditService.Append(new GxPAuditEntryInput(
            tenantKey,
            caller.ActorId,
            "FILE_MONITORING_REPORT",
            "AtlasMonitoringVisitRecord",
            visitId.ToString("D"),
            reasonForChange.Trim(),
            payloadJson,
            completedAtUtc));

        MonitoringVisitSummary updated = existing with
        {
            Status = "Reported",
            CompletedAtUtc = completedAtUtc,
            Findings = normalizedFindings,
            AuditBlockHash = audit.BlockHash,
        };

        _visits[visitId] = updated;
        return Task.FromResult(updated);
    }

    public Task<IReadOnlyList<MonitoringVisitSummary>> ListVisitsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MonitoringVisitSummary[] results = _visits.Values
            .Where(v => v.TenantKey == tenantKey
                && v.StudyKey == studyKey
                && (!siteKey.HasValue || v.SiteKey == siteKey.Value))
            .OrderBy(static v => v.ScheduledDateUtc)
            .ToArray();
        return Task.FromResult<IReadOnlyList<MonitoringVisitSummary>>(results);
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
