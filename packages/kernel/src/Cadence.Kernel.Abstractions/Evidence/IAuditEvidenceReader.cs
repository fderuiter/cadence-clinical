using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Recovery;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Evidence;

/// <summary>
/// Authorized query over the kernel's hash-chained change evidence (<c>kernel.audit_entries</c> joined with
/// <c>kernel.provenance_activities</c>), supporting closed <c>[From, To]</c> time windows without shortening
/// underlying retention (CORE-FEAT-743, CORE-AMB-708).
/// </summary>
public interface IAuditEvidenceReader
{
    /// <summary>Reads a bounded page of readable change evidence visible to the current actor in <paramref name="tenant"/>.</summary>
    Task<AuditEvidencePage> ReadAsync(TenantId tenant, AuditEvidenceQuery query, CancellationToken cancellationToken);
}

/// <summary>Filter criteria for <see cref="IAuditEvidenceReader"/>.</summary>
/// <param name="Scope">Optional target node scope; null queries the tenant's visible evidence.</param>
/// <param name="ActorId">Optional actor id filter.</param>
/// <param name="DelegatedClientId">Optional delegated OAuth/SMART client id filter.</param>
/// <param name="Outcome">Optional command outcome filter (e.g. <c>Committed</c>, <c>Denied</c>, <c>Refused</c>).</param>
/// <param name="From">Inclusive lower bound on <see cref="AuditEvidenceEntry.RecordedAt"/>.</param>
/// <param name="To">Inclusive upper bound on <see cref="AuditEvidenceEntry.RecordedAt"/> (never shortens retention).</param>
/// <param name="AfterSequence">Optional exclusive sequence cursor for forward pagination.</param>
/// <param name="Limit">Maximum entries to return (1 to <see cref="MaxLimit"/>).</param>
public sealed record AuditEvidenceQuery(
    NodeRef? Scope = null,
    string? ActorId = null,
    string? DelegatedClientId = null,
    string? Outcome = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    long? AfterSequence = null,
    int Limit = 50)
{
    /// <summary>Maximum number of audit evidence entries returned in a single page.</summary>
    public const int MaxLimit = 200;
}

/// <summary>One readable hash-chained audit evidence record visible within the caller's authorized scope.</summary>
public sealed record AuditEvidenceEntry(
    Guid Id,
    long Sequence,
    DateTimeOffset RecordedAt,
    DateTimeOffset? OccurredValid,
    string ActorId,
    string? DelegatedClientId,
    string Action,
    string Outcome,
    string? AggregateType,
    string? AggregateId,
    long? AggregateVersion,
    string ReasonForChange,
    Guid ActivityId,
    string Changes,
    string PredecessorHash,
    string Hash,
    string HashVersion) : IKernelAuditHashable;

/// <summary>A page of readable audit evidence and the sequence cursor for the next page, if any.</summary>
public sealed record AuditEvidencePage(
    IReadOnlyList<AuditEvidenceEntry> Entries,
    long? NextSequence);
