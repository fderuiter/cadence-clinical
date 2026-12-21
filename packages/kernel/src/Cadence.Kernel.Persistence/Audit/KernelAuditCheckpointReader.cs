using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cadence.Kernel.Persistence.Audit;

/// <summary>
/// Reads the latest signed <see cref="AuditCheckpointEnvelope"/> for a tenant from <c>kernel.audit_chain_seals</c>
/// (<c>PLAT-FEAT-703</c> Req 5). Backward-compatible with legacy unsigned seal rows.
/// </summary>
internal sealed class KernelAuditCheckpointReader(
    KernelTenantDbContextFactory contextFactory) : IAuditCheckpointReader
{
    public async Task<AuditCheckpointEnvelope?> GetLatestAsync(
        TenantId tenant,
        CancellationToken cancellationToken = default)
    {
        if (tenant.IsEmpty)
        {
            return null;
        }

        string kernelChainId = KernelAuditChainSealer.ChainIdFor(tenant);
        await using KernelDbContext db = contextFactory.Create(tenant);
        AuditChainSeal? latest = await db.AuditChainSeals.AsNoTracking()
            .Where(s => s.TenantId == tenant && s.ChainId == kernelChainId && s.SignatureBase64 != null)
            .OrderByDescending(s => s.Sequence)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (latest is null
            || string.IsNullOrWhiteSpace(latest.SignatureBase64)
            || string.IsNullOrWhiteSpace(latest.KeyId)
            || string.IsNullOrWhiteSpace(latest.Algorithm)
            || string.IsNullOrWhiteSpace(latest.EnvelopeVersion))
        {
            return null;
        }

        return new AuditCheckpointEnvelope(
            latest.Id,
            latest.TenantId,
            string.IsNullOrWhiteSpace(latest.ChainId) ? kernelChainId : latest.ChainId,
            latest.Sequence,
            latest.Hash,
            latest.CutoffAtUtc ?? latest.SealedAt,
            latest.SealedAt,
            latest.SealedBy,
            latest.KeyId,
            latest.Algorithm,
            latest.EnvelopeVersion,
            latest.SignatureBase64);
    }
}

/// <summary>
/// Default <see cref="IAuditCheckpointCustodySink"/> that records structured telemetry when a signed checkpoint is
/// published; production hosts must replace this with an external WORM / object-lock / immutable ledger sink.
/// </summary>
internal sealed partial class LoggingAuditCheckpointCustodySink(
    ILogger<LoggingAuditCheckpointCustodySink> logger) : IAuditCheckpointCustodySink
{
    public bool IsIndependentDurableCustody => false;

    public string ProviderName => "logging";

    public Task<AuditCheckpointEnvelope> PublishAsync(AuditCheckpointEnvelope checkpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        LogCheckpointPublished(
            logger,
            checkpoint.CheckpointId,
            checkpoint.TenantId.Value,
            checkpoint.ChainId,
            checkpoint.EntryCount,
            checkpoint.KeyId);
        return Task.FromResult(checkpoint);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Published signed audit checkpoint {CheckpointId} for tenant {TenantId} chain {ChainId} at sequence {EntryCount} (kid={KeyId}).")]
    private static partial void LogCheckpointPublished(
        ILogger logger,
        Guid checkpointId,
        Guid tenantId,
        string chainId,
        long entryCount,
        string keyId);
}
