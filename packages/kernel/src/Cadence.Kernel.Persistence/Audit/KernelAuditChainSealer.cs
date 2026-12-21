using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cadence.Kernel.Persistence.Audit;

/// <summary>What sealing one tenant's chain did.</summary>
internal enum SealOutcome
{
    /// <summary>The chain was intact and a new seal was written at its head.</summary>
    Sealed,

    /// <summary>The chain was intact and already sealed at its head (or empty).</summary>
    UpToDate,

    /// <summary>Verification failed; no seal was written.</summary>
    Broken,
}

/// <summary>The result of sealing one tenant's chain.</summary>
internal sealed record SealResult(
    TenantId TenantId,
    SealOutcome Outcome,
    AuditChainVerification Verification,
    AuditCheckpointEnvelope? Checkpoint = null);

/// <summary>
/// Periodic root sealing of the per-tenant audit chains (spec §5.3, <c>PLAT-FEAT-703</c> Req 5): verifies a chain end
/// to end and, when it is intact and has grown, records an asymmetrically signed checkpoint of its head and dispatches
/// it to <see cref="IAuditCheckpointCustodySink"/>. A seal is never written over a broken chain, and a broken chain is
/// logged as critical. Runs as the named service account <see cref="SealerActorId"/> (K-TX-5).
/// </summary>
internal sealed partial class KernelAuditChainSealer(
    KernelTenantDbContextFactory contextFactory,
    KernelAuditChainVerifier verifier,
    IClock clock,
    ILogger<KernelAuditChainSealer> logger,
    IAuditCheckpointSigner? checkpointSigner = null,
    IAuditCheckpointCustodySink? custodySink = null,
    IHostEnvironment? hostEnvironment = null,
    IEnumerable<IAuditCheckpointChainSource>? chainSources = null)
{
    private readonly IAuditCheckpointChainSource[] _chainSources = chainSources?.ToArray() ?? [];

    /// <summary>The service account recorded on every seal.</summary>
    public static readonly string SealerActorId = Actor.ServiceAccount("audit-sealer").Id;

    /// <summary>Builds the canonical chain identifier for a tenant's Kernel audit chain.</summary>
    public static string ChainIdFor(TenantId tenant) => $"kernel.audit.{tenant.Value:D}";

    /// <summary>Builds the canonical chain identifier for a tenant's non-kernel schema audit chain.</summary>
    public static string SchemaChainIdFor(string schemaName, TenantId tenant)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaName);
        return $"{schemaName.Trim().ToLowerInvariant()}.audit.{tenant.Value:D}";
    }

    public async Task<SealResult> SealAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        if (checkpointSigner is null && hostEnvironment is not null && !hostEnvironment.IsDevelopment())
        {
            throw new InvalidOperationException(
                "IAuditCheckpointSigner is required to seal audit checkpoints outside Development (PLAT-FEAT-703 Req 5). " +
                "Register AddAuditCheckpointSigning(...) in host composition.");
        }

        var verification = await verifier.VerifyAsync(tenant, cancellationToken).ConfigureAwait(false);
        SealResult kernelResult;
        if (!verification.IsIntact)
        {
            LogBrokenChain(logger, tenant.Value, verification.BrokenAtSequence, verification.Problem);
            kernelResult = new SealResult(tenant, SealOutcome.Broken, verification);
        }
        else if (verification.EntriesChecked == 0)
        {
            kernelResult = new SealResult(tenant, SealOutcome.UpToDate, verification);
        }
        else
        {
            string chainId = ChainIdFor(tenant);
            DateTimeOffset cutoffAt = KernelTimestamps.ToStoredPrecision(verification.LastRecordedAt ?? clock.UtcNow);
            (SealOutcome outcome, AuditCheckpointEnvelope? envelope) = await SealChainAsync(
                tenant,
                chainId,
                verification.EntriesChecked,
                verification.LastHash,
                cutoffAt,
                cancellationToken).ConfigureAwait(false);

            kernelResult = new SealResult(tenant, outcome, verification, envelope);
        }

        await SealExternalChainsAsync(tenant, cancellationToken).ConfigureAwait(false);
        return kernelResult;
    }

    private async Task SealExternalChainsAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        foreach (IAuditCheckpointChainSource source in _chainSources)
        {
            IReadOnlyList<AuditCheckpointChainSnapshot> snapshots = await source
                .InspectTenantChainsAsync(tenant, cancellationToken)
                .ConfigureAwait(false);

            foreach (AuditCheckpointChainSnapshot snapshot in snapshots)
            {
                if (!snapshot.IsIntact)
                {
                    LogBrokenSchemaChain(logger, tenant.Value, snapshot.SchemaName, snapshot.Problem);
                    continue;
                }

                if (snapshot.EntryCount <= 0)
                {
                    continue;
                }

                await SealChainAsync(
                    tenant,
                    snapshot.ChainId,
                    snapshot.EntryCount,
                    snapshot.FinalDigest,
                    KernelTimestamps.ToStoredPrecision(snapshot.CutoffAtUtc),
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<(SealOutcome Outcome, AuditCheckpointEnvelope? Envelope)> SealChainAsync(
        TenantId tenant,
        string chainId,
        long entryCount,
        string finalDigest,
        DateTimeOffset cutoffAt,
        CancellationToken cancellationToken)
    {
        await using var db = contextFactory.Create(tenant);
        bool alreadySealed = await db.AuditChainSeals.AsNoTracking()
            .AnyAsync(
                s => s.TenantId == tenant && s.ChainId == chainId && s.Sequence == entryCount,
                cancellationToken)
            .ConfigureAwait(false);
        if (alreadySealed)
        {
            return (SealOutcome.UpToDate, null);
        }

        var checkpointId = Guid.CreateVersion7();
        var sealedAt = KernelTimestamps.ToStoredPrecision(clock.UtcNow);

        AuditCheckpointEnvelope? envelope = checkpointSigner?.Sign(
            checkpointId,
            tenant,
            chainId,
            entryCount,
            finalDigest,
            cutoffAt,
            sealedAt,
            SealerActorId);

        // Publish to independent custody BEFORE inserting the insert-only seal row: if custody delivery fails,
        // no seal row is written for this sequence, so the next pass automatically retries sealing and publishing.
        if (envelope is not null && custodySink is not null)
        {
            await custodySink.PublishAsync(envelope, cancellationToken).ConfigureAwait(false);
        }

        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.audit_chain_seals (
                id, tenant_id, sequence, hash, sealed_at, sealed_by,
                chain_id, cutoff_at_utc, key_id, algorithm, envelope_version, signature_base64)
            VALUES (
                {checkpointId}, {tenant.Value}, {entryCount}, {finalDigest}, {sealedAt}, {SealerActorId},
                {envelope?.ChainId ?? chainId}, {envelope?.CutoffAtUtc ?? cutoffAt}, {envelope?.KeyId}, {envelope?.Algorithm}, {envelope?.EnvelopeVersion}, {envelope?.SignatureBase64})
            ON CONFLICT (tenant_id, chain_id, sequence) DO NOTHING
            """,
            cancellationToken).ConfigureAwait(false);

        return inserted == 1 ? (SealOutcome.Sealed, envelope) : (SealOutcome.UpToDate, null);
    }

    /// <summary>
    /// Seals every tenant's chain, one tenant at a time, each through a connection scoped to that tenant (ADR-2250
    /// rule 3). A tenant with no chain yet is up to date.
    /// </summary>
    public async Task<IReadOnlyList<SealResult>> SealAllAsync(CancellationToken cancellationToken)
    {
        var tenants = await contextFactory.ListTenantsAsync(cancellationToken).ConfigureAwait(false);

        var results = new List<SealResult>(tenants.Count);
        foreach (var tenant in tenants)
        {
            results.Add(await SealAsync(tenant, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "Audit chain for tenant {Tenant} is broken at sequence {Sequence}: {Problem}. It was not sealed.")]
    private static partial void LogBrokenChain(ILogger logger, Guid tenant, long? sequence, string? problem);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Audit chain for tenant {Tenant} schema {SchemaName} is broken: {Problem}. It was not sealed.")]
    private static partial void LogBrokenSchemaChain(ILogger logger, Guid tenant, string schemaName, string? problem);
}
