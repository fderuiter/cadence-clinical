using System;

namespace Cadence.Kernel.Persistence.Governance;

/// <summary>
/// Insert-only legal-hold lifecycle event stored in <c>kernel.legal_holds</c> with forced PostgreSQL Tenant RLS
/// (<c>PLAT-FEAT-703</c> Req 8). Placing a hold appends an <c>Active</c> row; releasing it appends a <c>Released</c>
/// row for the same <see cref="HoldId"/>, preserving complete immutable history.
/// </summary>
internal sealed class LegalHoldEventRecord
{
    public Guid EventId { get; init; }
    public Guid HoldId { get; init; }
    public TenantId TenantId { get; init; }
    public string Scope { get; init; } = string.Empty;
    public string ScopeKey { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string ActorId { get; init; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; init; }
}

/// <summary>
/// Insert-only disposition decision record stored in <c>kernel.disposition_decisions</c> with forced PostgreSQL
/// Tenant RLS (<c>PLAT-FEAT-703</c> Req 8). Retains the outcome of every guarded disposition evaluation.
/// </summary>
internal sealed class DispositionDecisionEntityRecord
{
    public Guid DecisionId { get; init; }
    public TenantId TenantId { get; init; }
    public string Scope { get; init; } = string.Empty;
    public string ScopeKey { get; init; } = string.Empty;
    public string RecordClass { get; init; } = string.Empty;
    public string Operation { get; init; } = string.Empty;
    public string Decision { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string ActorId { get; init; } = string.Empty;
    public DateTimeOffset DecidedAtUtc { get; init; }
    public string? HoldSummaryJson { get; init; }
}
