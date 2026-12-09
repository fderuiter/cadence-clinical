using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Audit;

/// <summary>
/// Result of inspecting a tenant's durable PostgreSQL Kernel audit chain (<c>kernel.audit_entries</c>,
/// <c>kernel.audit_chain_heads</c>, and <c>kernel.audit_chain_seals</c>).
/// </summary>
/// <param name="IsIntact">True when every sequence, predecessor link, hash, head, and seal verified cleanly.</param>
/// <param name="EntriesChecked">Number of Kernel audit entries verified.</param>
/// <param name="LatestSealSequence">Highest sealed sequence in <c>kernel.audit_chain_seals</c>, or 0 if unsealed.</param>
/// <param name="LastHash">Hash of the last verified entry (<c>GENESIS</c> when empty).</param>
/// <param name="BrokenAtSequence">Sequence number of the first broken link or seal discrepancy.</param>
/// <param name="Problem">Diagnostic problem description when <paramref name="IsIntact"/> is false.</param>
/// <param name="OrderedEntryHashes">Ordered entry hashes verified up to <paramref name="EntriesChecked"/>.</param>
public sealed record KernelAuditChainInspectionResult(
    bool IsIntact,
    long EntriesChecked,
    long LatestSealSequence,
    string LastHash,
    long? BrokenAtSequence,
    string? Problem,
    IReadOnlyList<string> OrderedEntryHashes);

/// <summary>
/// Public persistence-layer inspection port bridging <see cref="KernelAuditChainVerifier"/>
/// to <c>Cadence.Platform.Host</c> audit integrity endpoints.
/// </summary>
public interface IKernelAuditChainInspectionService
{
    /// <summary>Verifies the tenant's Kernel audit chain and returns seal and hash details.</summary>
    /// <param name="tenant">Kernel tenant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<KernelAuditChainInspectionResult> InspectAsync(TenantId tenant, CancellationToken cancellationToken = default);
}

internal sealed class KernelAuditChainInspectionService(
    KernelTenantDbContextFactory contextFactory,
    KernelAuditChainVerifier verifier) : IKernelAuditChainInspectionService
{
    private readonly KernelTenantDbContextFactory _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    private readonly KernelAuditChainVerifier _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));

    public async Task<KernelAuditChainInspectionResult> InspectAsync(
        TenantId tenant,
        CancellationToken cancellationToken = default)
    {
        AuditChainVerification verification = await _verifier.VerifyAsync(tenant, cancellationToken).ConfigureAwait(false);

        await using KernelDbContext db = _contextFactory.Create(tenant);
        long latestSeal = await db.AuditChainSeals.AsNoTracking()
            .Where(s => s.TenantId == tenant)
            .Select(s => (long?)s.Sequence)
            .MaxAsync(cancellationToken)
            .ConfigureAwait(false) ?? 0L;

        List<string> hashes = verification.EntriesChecked > 0
            ? await db.AuditEntries.AsNoTracking()
                .Where(e => e.TenantId == tenant && e.Sequence <= verification.EntriesChecked)
                .OrderBy(e => e.Sequence)
                .Select(e => e.Hash)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false)
            : [];

        return new KernelAuditChainInspectionResult(
            verification.IsIntact,
            verification.EntriesChecked,
            latestSeal,
            verification.LastHash,
            verification.BrokenAtSequence,
            verification.Problem,
            hashes);
    }
}
