using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Runtime;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>
/// Append-only, forced-RLS operational incident log backed by <c>kernel.operational_incidents</c> (<c>CORE-FEAT-758</c>).
/// </summary>
internal sealed partial class KernelOperationalIncidentLog(
    KernelTenantDbContextFactory contextFactory) : IOperationalIncidentLog
{
    public async Task<OperationalIncidentRecord> RecordAsync(
        OperationalIncidentRecord incident,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incident);
        if (incident.TenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId is required.", nameof(incident));
        }

        string safeCorrelationId = SanitizeCorrelationId(incident.CorrelationId);
        Guid incidentId = incident.IncidentId == Guid.Empty ? Guid.NewGuid() : incident.IncidentId;
        var entity = new OperationalIncidentEntityRecord
        {
            IncidentId = incidentId,
            TenantId = incident.TenantId,
            CorrelationId = safeCorrelationId,
            AffectedFamily = incident.AffectedFamily.ToString(),
            Severity = incident.Severity.ToString(),
            Category = string.IsNullOrWhiteSpace(incident.Category) ? "runtime.incident" : incident.Category.Trim(),
            Summary = string.IsNullOrWhiteSpace(incident.Summary) ? "Operational incident recorded." : incident.Summary.Trim(),
            ScopeKey = string.IsNullOrWhiteSpace(incident.ScopeKey) ? null : incident.ScopeKey.Trim(),
            OccurredAtUtc = incident.OccurredAtUtc,
            ResolvedAtUtc = incident.ResolvedAtUtc,
        };

        await using KernelDbContext db = contextFactory.Create(incident.TenantId);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.operational_incidents (
                incident_id, tenant_id, correlation_id, affected_family, severity,
                category, summary, scope_key, occurred_at_utc, resolved_at_utc)
            VALUES (
                {entity.IncidentId}, {entity.TenantId.Value}, {entity.CorrelationId}, {entity.AffectedFamily}, {entity.Severity},
                {entity.Category}, {entity.Summary}, {entity.ScopeKey}, {entity.OccurredAtUtc}, {entity.ResolvedAtUtc})
            """,
            cancellationToken).ConfigureAwait(false);

        return Map(entity);
    }

    public async Task<IReadOnlyList<OperationalIncidentRecord>> ListAsync(
        OperationalIncidentQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.TenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId is required.", nameof(query));
        }

        int boundedLimit = Math.Clamp(query.Limit, 1, 200);
        await using KernelDbContext db = contextFactory.Create(query.TenantId);
        IQueryable<OperationalIncidentEntityRecord> q = db.OperationalIncidents.AsNoTracking()
            .Where(i => i.TenantId == query.TenantId);

        if (query.AffectedFamily.HasValue)
        {
            string familyName = query.AffectedFamily.Value.ToString();
            q = q.Where(i => i.AffectedFamily == familyName);
        }

        if (!string.IsNullOrWhiteSpace(query.ScopeKey))
        {
            string scope = query.ScopeKey.Trim();
            q = q.Where(i => i.ScopeKey == scope);
        }

        var rows = await q
            .OrderByDescending(i => i.OccurredAtUtc)
            .Take(boundedLimit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(Map).ToList();
    }

    private static string SanitizeCorrelationId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return $"corr-{Guid.NewGuid():N}";
        }

        string trimmed = value.Trim();
        return SafeCorrelationRegex().IsMatch(trimmed) ? trimmed : $"corr-{Guid.NewGuid():N}";
    }

    private static OperationalIncidentRecord Map(OperationalIncidentEntityRecord e) =>
        new(
            e.IncidentId,
            e.TenantId,
            e.CorrelationId,
            Enum.TryParse<OperationFamily>(e.AffectedFamily, out var family) ? family : OperationFamily.ClinicalRead,
            Enum.TryParse<OperationalIncidentSeverity>(e.Severity, out var severity) ? severity : OperationalIncidentSeverity.Info,
            e.Category,
            e.Summary,
            e.ScopeKey,
            e.OccurredAtUtc,
            e.ResolvedAtUtc);

    [GeneratedRegex(@"^[A-Za-z0-9._:-]{4,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeCorrelationRegex();
}
