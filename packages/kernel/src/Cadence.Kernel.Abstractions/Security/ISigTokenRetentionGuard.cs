using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Security;

/// <summary>
/// Receipt-backed retention guard evaluated before background pruning physically deletes expired
/// <c>consumed_signature_tokens</c> rows (<c>CORE-NFR-710</c>, <c>PLAT-FEAT-703</c> Req 8).
/// Any token ID still referenced by a retained electronic signature receipt must be returned as protected
/// so replay-evidence rows are never deleted while their linked signed record remains retained.
/// </summary>
public interface ISigTokenRetentionGuard
{
    /// <summary>
    /// Returns the subset of <paramref name="candidateTokenIds"/> that are still referenced by retained
    /// signature receipts and therefore MUST NOT be physically deleted.
    /// </summary>
    /// <param name="candidateTokenIds">Expired token IDs being considered for pruning.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Set of token IDs that remain protected from deletion.</returns>
    Task<IReadOnlySet<string>> GetProtectedTokenIdsAsync(
        IReadOnlyCollection<string> candidateTokenIds,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Fail-closed default <see cref="ISigTokenRetentionGuard"/> used when no receipt-backed retention guard is
/// registered in DI. Treats every candidate token ID as protected so pruning never deletes tokens without
/// positive confirmation from the signature receipt store.
/// </summary>
public sealed class FailClosedSigTokenRetentionGuard : ISigTokenRetentionGuard
{
    /// <summary>Singleton fail-closed guard instance.</summary>
    public static FailClosedSigTokenRetentionGuard Instance { get; } = new();

    private FailClosedSigTokenRetentionGuard()
    {
    }

    /// <inheritdoc />
    public Task<IReadOnlySet<string>> GetProtectedTokenIdsAsync(
        IReadOnlyCollection<string> candidateTokenIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidateTokenIds);
        IReadOnlySet<string> allProtected = new HashSet<string>(candidateTokenIds, StringComparer.Ordinal);
        return Task.FromResult(allProtected);
    }
}
