using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Time;

namespace Cadence.Apps.Ctms.Infrastructure.Kernel;

/// <summary>
/// Deterministic in-memory implementation of <see cref="ICtmsKernelTrustClient"/> used in isolated CTMS hosts where
/// <c>KERNEL_SERVICE_URL</c> is not configured. Preserves full <c>K-TIME-1</c> bitemporal period semantics and tenant isolation.
/// </summary>
public sealed class InMemoryCtmsKernelTrustClient(IClock clock) : ICtmsKernelTrustClient
{
    private readonly ConcurrentDictionary<(TenantId TenantId, Guid GrantId), StoredGrant> _grants = new();
    private readonly ConcurrentDictionary<(TenantId TenantId, string IdempotencyKey), Guid> _idempotency = new();
    private readonly object _gate = new();

    public Task<IReadOnlyList<CtmsKernelGrantRecord>> ListSiteGrantsAsync(
        TenantId tenantId,
        string? tenantCode,
        string studyCode,
        string siteCode,
        DateTimeOffset? validAt,
        DateTimeOffset? knownAt,
        bool includeInactive,
        CancellationToken ct)
    {
        lock (_gate)
        {
            DateTimeOffset now = clock.UtcNow;
            DateTimeOffset effectiveValidAt = validAt ?? knownAt ?? now;
            DateTimeOffset effectiveKnownAt = knownAt ?? validAt ?? now;
            bool pointInTimeQuery = validAt.HasValue || knownAt.HasValue;

            var results = new List<CtmsKernelGrantRecord>();
            foreach (var kvp in _grants)
            {
                if (kvp.Key.TenantId != tenantId)
                {
                    continue;
                }

                var stored = kvp.Value;
                if (!string.Equals(stored.StudyCode, studyCode, StringComparison.Ordinal)
                    || !string.Equals(stored.SiteCode, siteCode, StringComparison.Ordinal))
                {
                    continue;
                }

                var knownPeriods = stored.Periods
                    .Where(p => p.RecordedFrom <= effectiveKnownAt && (p.RecordedTo is null || effectiveKnownAt < p.RecordedTo.Value))
                    .OrderBy(p => p.ValidFrom)
                    .ToList();

                if (pointInTimeQuery && knownPeriods.Count == 0)
                {
                    continue;
                }

                var activePeriod = knownPeriods.FirstOrDefault(p =>
                    p.ValidFrom <= effectiveValidAt && (p.ValidTo is null || effectiveValidAt < p.ValidTo.Value));

                bool inEffect = activePeriod is not null;
                if (!includeInactive && !inEffect)
                {
                    continue;
                }

                var displayPeriod = activePeriod ?? knownPeriods.LastOrDefault() ?? stored.Periods[^1];
                bool revokedAtKnownTime = stored.RevokedAt.HasValue && stored.RevokedAt.Value <= effectiveKnownAt;

                results.Add(new CtmsKernelGrantRecord(
                    GrantId: stored.GrantId,
                    StudyCode: stored.StudyCode,
                    SiteCode: stored.SiteCode,
                    GranteeId: stored.GranteeId,
                    RoleCode: "SITE_COORDINATOR",
                    Capabilities: stored.Capabilities,
                    IssuedBy: stored.IssuedBy,
                    InEffect: inEffect,
                    ValidFrom: displayPeriod.ValidFrom,
                    ValidTo: displayPeriod.ValidTo,
                    Revoked: revokedAtKnownTime,
                    Periods: stored.Periods.ToList()));
            }

            return Task.FromResult<IReadOnlyList<CtmsKernelGrantRecord>>(
                results.OrderBy(r => r.ValidFrom).ThenBy(r => r.GrantId).ToList());
        }
    }

    public Task<CtmsKernelGrantRecord> IssueOrDelegateSiteGrantAsync(
        TenantId tenantId,
        string? tenantCode,
        string studyCode,
        string siteCode,
        string granteeId,
        IReadOnlyList<string> taskCodes,
        DateTimeOffset validFrom,
        string actorSubject,
        IReadOnlyList<string> actorRoles,
        string reasonForChange,
        string idempotencyKey,
        CancellationToken ct)
    {
        lock (_gate)
        {
            if (_idempotency.TryGetValue((tenantId, idempotencyKey), out Guid existingId)
                && _grants.TryGetValue((tenantId, existingId), out var existing))
            {
                return Task.FromResult(ToCurrentRecord(existing, clock.UtcNow));
            }

            DateTimeOffset now = clock.UtcNow;
            Guid grantId = Guid.NewGuid();
            var initialPeriod = new CtmsKernelGrantPeriod(validFrom, null, now, null);
            var stored = new StoredGrant(
                GrantId: grantId,
                StudyCode: studyCode,
                SiteCode: siteCode,
                GranteeId: granteeId,
                Capabilities: taskCodes.Count > 0 ? taskCodes.ToArray() : ["collection.record"],
                IssuedBy: actorSubject,
                Periods: [initialPeriod],
                RevokedAt: null);

            _grants[(tenantId, grantId)] = stored;
            _idempotency[(tenantId, idempotencyKey)] = grantId;
            return Task.FromResult(ToCurrentRecord(stored, now));
        }
    }

    public Task<CtmsKernelGrantRecord?> RevokeSiteGrantAsync(
        TenantId tenantId,
        string? tenantCode,
        Guid grantId,
        string studyCode,
        string siteCode,
        DateTimeOffset effectiveAt,
        string actorSubject,
        IReadOnlyList<string> actorRoles,
        string reasonForChange,
        string idempotencyKey,
        CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_grants.TryGetValue((tenantId, grantId), out var stored))
            {
                return Task.FromResult<CtmsKernelGrantRecord?>(null);
            }

            DateTimeOffset now = clock.UtcNow;
            var updatedPeriods = new List<CtmsKernelGrantPeriod>();
            foreach (var period in stored.Periods)
            {
                if (period.RecordedTo is not null)
                {
                    updatedPeriods.Add(period);
                    continue;
                }

                updatedPeriods.Add(period with { RecordedTo = now });
                if (period.ValidFrom < effectiveAt)
                {
                    DateTimeOffset? boundedTo = period.ValidTo.HasValue && period.ValidTo.Value < effectiveAt
                        ? period.ValidTo
                        : effectiveAt;
                    updatedPeriods.Add(new CtmsKernelGrantPeriod(period.ValidFrom, boundedTo, now, null));
                }
            }

            var updated = stored with
            {
                Periods = updatedPeriods,
                RevokedAt = now,
            };
            _grants[(tenantId, grantId)] = updated;
            return Task.FromResult<CtmsKernelGrantRecord?>(ToCurrentRecord(updated, now));
        }
    }

    private static CtmsKernelGrantRecord ToCurrentRecord(StoredGrant stored, DateTimeOffset now)
    {
        var openPeriods = stored.Periods.Where(p => p.RecordedTo is null).ToList();
        var activePeriod = openPeriods.FirstOrDefault(p =>
            p.ValidFrom <= now && (p.ValidTo is null || now < p.ValidTo.Value));
        var display = activePeriod ?? openPeriods.LastOrDefault() ?? stored.Periods[^1];
        return new CtmsKernelGrantRecord(
            GrantId: stored.GrantId,
            StudyCode: stored.StudyCode,
            SiteCode: stored.SiteCode,
            GranteeId: stored.GranteeId,
            RoleCode: "SITE_COORDINATOR",
            Capabilities: stored.Capabilities,
            IssuedBy: stored.IssuedBy,
            InEffect: activePeriod is not null && !stored.RevokedAt.HasValue,
            ValidFrom: display.ValidFrom,
            ValidTo: display.ValidTo,
            Revoked: stored.RevokedAt.HasValue,
            Periods: stored.Periods.ToList());
    }

    private sealed record StoredGrant(
        Guid GrantId,
        string StudyCode,
        string SiteCode,
        string GranteeId,
        IReadOnlyList<string> Capabilities,
        string IssuedBy,
        IReadOnlyList<CtmsKernelGrantPeriod> Periods,
        DateTimeOffset? RevokedAt);
}
