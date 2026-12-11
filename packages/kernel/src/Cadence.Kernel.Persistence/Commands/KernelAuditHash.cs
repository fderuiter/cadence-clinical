using System;

using Cadence.Kernel.Recovery;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>
/// The kernel audit chain's hashing rule (spec §5.3, CORE-FEAT-742): SHA-256, lower-case hex, over a canonical JSON
/// array of every field of <see cref="AuditEntryRecord"/> except <see cref="AuditEntryRecord.Hash"/>, in a fixed
/// order. Times are UTC with exactly six fractional digits, the precision PostgreSQL stores, so a chain verifies after
/// a database round-trip. Supports <see cref="EnvelopeV1"/> for legacy rows and <see cref="EnvelopeV2"/> for new rows
/// capturing delegated client identity, event time (<see cref="AuditEntryRecord.OccurredValid"/>), and outcome.
/// </summary>
internal static class KernelAuditHash
{
    /// <summary>Predecessor of a tenant's first entry.</summary>
    public const string Genesis = KernelAuditCanonicalHash.Genesis;

    /// <summary>Legacy v1 canonical audit envelope identifier.</summary>
    public const string EnvelopeV1 = KernelAuditCanonicalHash.EnvelopeV1;

    /// <summary>Version 2 canonical audit envelope including delegated client, event time, and outcome.</summary>
    public const string EnvelopeV2 = KernelAuditCanonicalHash.EnvelopeV2;

    public static string Compute(AuditEntryRecord entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var input = ToInput(entry);
        return KernelAuditCanonicalHash.Compute(in input);
    }

    internal static string ComputeV1(AuditEntryRecord entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var input = ToInput(entry);
        return KernelAuditCanonicalHash.ComputeV1(in input);
    }

    internal static string ComputeV2(AuditEntryRecord entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var input = ToInput(entry);
        return KernelAuditCanonicalHash.ComputeV2(in input);
    }

    internal static string FormatTime(DateTimeOffset value) => KernelAuditCanonicalHash.FormatTime(value);

    private static KernelAuditHashInput ToInput(AuditEntryRecord entry) =>
        new(
            entry.TenantId,
            entry.Sequence,
            entry.RecordedAt,
            entry.OccurredValid,
            entry.ActorId,
            entry.DelegatedClientId,
            entry.Action,
            entry.Outcome,
            entry.AggregateType,
            entry.AggregateId,
            entry.AggregateVersion,
            entry.ReasonForChange,
            entry.ActivityId,
            entry.Changes,
            entry.PredecessorHash,
            entry.HashVersion);
}
