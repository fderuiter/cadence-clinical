using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Runtime;

/// <summary>Severity classification for operational incidents (<c>CORE-FEAT-758</c>).</summary>
public enum OperationalIncidentSeverity
{
    /// <summary>Informational operational transition.</summary>
    Info = 0,

    /// <summary>Non-blocking warning condition.</summary>
    Warning = 1,

    /// <summary>Degraded capability or partial dependency unavailability.</summary>
    Degraded = 2,

    /// <summary>Critical operational outage blocking regulated traffic.</summary>
    Critical = 3,
}

/// <summary>
/// Immutable, RLS-enforced operational incident record stored in <c>kernel.operational_incidents</c> with a privacy-safe
/// correlation identifier (<c>CORE-FEAT-758</c>).
/// </summary>
/// <param name="IncidentId">Unique incident identifier.</param>
/// <param name="TenantId">Owning tenant identifier (forced PostgreSQL RLS).</param>
/// <param name="CorrelationId">Privacy-safe correlation identifier (e.g., W3C trace ID or opaque UUID) free of PHI/secrets.</param>
/// <param name="AffectedFamily">Operation family affected by the incident.</param>
/// <param name="Severity">Operational severity.</param>
/// <param name="Category">Structured incident category (e.g., <c>readiness.degraded</c>, <c>config.rejected</c>).</param>
/// <param name="Summary">Sanitized operational summary free of clinical content and secrets.</param>
/// <param name="ScopeKey">Optional study or site scope key within the tenant.</param>
/// <param name="OccurredAtUtc">UTC timestamp when the incident occurred.</param>
/// <param name="ResolvedAtUtc">Optional UTC timestamp when the incident resolved.</param>
public sealed record OperationalIncidentRecord(
    Guid IncidentId,
    TenantId TenantId,
    string CorrelationId,
    OperationFamily AffectedFamily,
    OperationalIncidentSeverity Severity,
    string Category,
    string Summary,
    string? ScopeKey,
    DateTimeOffset OccurredAtUtc,
    DateTimeOffset? ResolvedAtUtc = null);

/// <summary>Scoped query parameters for listing historical operational incidents.</summary>
/// <param name="TenantId">Caller's verified tenant identifier.</param>
/// <param name="AffectedFamily">Optional operation family filter.</param>
/// <param name="ScopeKey">Optional scope key filter within the caller's permitted scope.</param>
/// <param name="Limit">Maximum number of incident records to return (bounded to 1..200).</param>
public sealed record OperationalIncidentQuery(
    TenantId TenantId,
    OperationFamily? AffectedFamily = null,
    string? ScopeKey = null,
    int Limit = 50);

/// <summary>Append-only, RLS-enforced operational incident log (<c>CORE-FEAT-758</c>).</summary>
public interface IOperationalIncidentLog
{
    /// <summary>Appends an immutable operational incident record to <c>kernel.operational_incidents</c>.</summary>
    Task<OperationalIncidentRecord> RecordAsync(
        OperationalIncidentRecord incident,
        CancellationToken cancellationToken = default);

    /// <summary>Lists historical operational incidents strictly within the queried tenant and optional scope.</summary>
    Task<IReadOnlyList<OperationalIncidentRecord>> ListAsync(
        OperationalIncidentQuery query,
        CancellationToken cancellationToken = default);
}
