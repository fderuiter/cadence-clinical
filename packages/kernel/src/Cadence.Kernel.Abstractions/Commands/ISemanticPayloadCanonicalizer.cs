using System;

namespace Cadence.Kernel.Commands;

/// <summary>
/// Explicit scoping tuple for kernel command idempotency reconciliation (<c>CORE-FEAT-704</c>).
/// Unscoped dimensions use <see cref="Guid.Empty"/> or <see cref="string.Empty"/> so composite uniqueness is
/// deterministic in PostgreSQL without NULL-inequality ambiguity.
/// </summary>
/// <param name="SponsorId">Sponsor organization identifier, or <see cref="Guid.Empty"/> when not sponsor-scoped.</param>
/// <param name="StudyId">Study identifier, or <see cref="Guid.Empty"/> when not study-scoped.</param>
/// <param name="DelegatedClientId">Trimmed OAuth/SMART delegated client identifier, or <see cref="string.Empty"/> when direct.</param>
/// <param name="CommandType">Canonical command type name.</param>
public readonly record struct IdempotencyScope(
    Guid SponsorId,
    Guid StudyId,
    string DelegatedClientId,
    string CommandType);

/// <summary>
/// Produces deterministic canonical representations and SHA-256 digests of kernel command payloads for scoped
/// idempotency reconciliation (<c>CORE-FEAT-704</c>).
/// </summary>
/// <remarks>
/// Canonicalization applies Unicode NFC normalization, exact decimal normalization (stripping trailing fractional zeros
/// and normalizing <c>-0</c> to <c>0</c>), fixed lexicographic property ordering, ordered array preservation,
/// distinction between omitted optional fields and explicit <c>null</c>, and exclusion of transport or server-assigned
/// receipt metadata (<c>FileName</c>, <c>RecordedAt</c>, <c>ActivityId</c>, <c>CorrelationId</c>, <c>CausationId</c>).
/// </remarks>
public interface ISemanticPayloadCanonicalizer
{
    /// <summary>Produces the canonical JSON representation of <paramref name="command"/>.</summary>
    string Canonicalize(ICommand command, Type commandType, ProposalId? proposal = null);

    /// <summary>Produces the canonical JSON representation of a raw JSON payload string.</summary>
    string CanonicalizeJson(string json);

    /// <summary>Computes the lowercase SHA-256 hex digest of the canonicalized command payload.</summary>
    string ComputeDigest(ICommand command, Type commandType, ProposalId? proposal = null);
}
