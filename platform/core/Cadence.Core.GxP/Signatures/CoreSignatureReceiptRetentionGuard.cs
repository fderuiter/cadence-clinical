using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Persistence;
using Cadence.Kernel.Security;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Signatures;

/// <summary>
/// Core-owned <see cref="ISigTokenRetentionGuard"/> backed by <c>core.electronic_signature_receipts</c>
/// (<c>CORE-NFR-710</c>). Executes a single-schema query in <c>core</c> (zero cross-schema SQL joins) to
/// protect any consumed signature token ID that is still referenced by a persisted electronic signature receipt.
/// </summary>
/// <param name="scopes">Service scope factory used to resolve <see cref="CoreSignatureTokenDbContext"/>.</param>
public sealed class CoreSignatureReceiptRetentionGuard(IServiceScopeFactory scopes) : ISigTokenRetentionGuard
{
    private readonly IServiceScopeFactory _scopes = scopes ?? throw new ArgumentNullException(nameof(scopes));

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> GetProtectedTokenIdsAsync(
        IReadOnlyCollection<string> candidateTokenIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidateTokenIds);
        if (candidateTokenIds.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        string[] distinctCandidates = candidateTokenIds
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (distinctCandidates.Length == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        CoreSignatureTokenDbContext? db = scope.ServiceProvider.GetService<CoreSignatureTokenDbContext>();
        if (db is null)
        {
            // Fail closed if the Core receipt context is unavailable in this host.
            return new HashSet<string>(distinctCandidates, StringComparer.Ordinal);
        }

        List<string> referenced = await db.ElectronicSignatureReceipts
            .AsNoTracking()
            .Where(r => r.SignatureTokenId != null && distinctCandidates.Contains(r.SignatureTokenId))
            .Select(r => r.SignatureTokenId!)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new HashSet<string>(referenced, StringComparer.Ordinal);
    }
}
