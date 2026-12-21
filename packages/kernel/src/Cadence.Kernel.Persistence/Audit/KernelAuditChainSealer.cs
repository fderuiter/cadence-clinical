using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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

    /// <summary>An unexpected transient or operational error prevented sealing this chain.</summary>
    Failed,
}

/// <summary>The result of sealing one non-kernel (product/core) chain for a tenant.</summary>
internal sealed record ChainSealResult(
    string ChainId,
    string SchemaName,
    SealOutcome Outcome,
    AuditCheckpointEnvelope? Checkpoint = null,
    string? Problem = null);

/// <summary>The result of sealing one tenant's chain and any registered external schema chains.</summary>
internal sealed record SealResult(
    TenantId TenantId,
    SealOutcome Outcome,
    AuditChainVerification Verification,
    AuditCheckpointEnvelope? Checkpoint = null,
    IReadOnlyList<ChainSealResult>? ExternalChains = null);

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

    /// <summary>
    /// Derives a deterministic RFC 4122 (v5-shaped) checkpoint identifier from
    /// <c>(tenant, chainId, entryCount, finalDigest)</c> so retries after a database write failure reuse the same
    /// checkpoint identity and hit the custody sink's idempotency path instead of creating duplicate WORM objects.
    /// </summary>
    public static Guid ComputeDeterministicCheckpointId(
        TenantId tenant,
        string chainId,
        long entryCount,
        string finalDigest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(finalDigest);

        byte[] digest = SHA256.HashData(
            Encoding.UTF8.GetBytes($"{tenant.Value:D}|{chainId}|{entryCount}|{finalDigest}"));
        Span<byte> guidBytes = stackalloc byte[16];
        digest.AsSpan(0, 16).CopyTo(guidBytes);
        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes, bigEndian: true);
    }

    public async Task<SealResult> SealAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        EnsureSignerConfigured();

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

        IReadOnlyList<ChainSealResult> externalResults = await SealExternalChainsAsync(tenant, cancellationToken)
            .ConfigureAwait(false);
        return kernelResult with { ExternalChains = externalResults };
    }

    private void EnsureSignerConfigured()
    {
        if (checkpointSigner is null && hostEnvironment is not null && !hostEnvironment.IsDevelopment())
        {
            throw new InvalidOperationException(
                "IAuditCheckpointSigner is required to seal audit checkpoints outside Development (PLAT-FEAT-703 Req 5). " +
                "Register AddAuditCheckpointSigning(...) in host composition.");
        }
    }

    private async Task<IReadOnlyList<ChainSealResult>> SealExternalChainsAsync(
        TenantId tenant,
        CancellationToken cancellationToken)
    {
        if (_chainSources.Length == 0)
        {
            return [];
        }

        var outcomes = new List<ChainSealResult>();
        foreach (IAuditCheckpointChainSource source in _chainSources)
        {
            IReadOnlyList<AuditCheckpointChainSnapshot> snapshots;
            try
            {
                snapshots = await source
                    .InspectTenantChainsAsync(tenant, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                string sourceName = source.GetType().Name;
                LogExternalSourceFailed(logger, tenant.Value, sourceName, ex);
                outcomes.Add(new ChainSealResult($"source:{sourceName}", sourceName, SealOutcome.Failed, null, ex.Message));
                continue;
            }

            foreach (AuditCheckpointChainSnapshot snapshot in snapshots)
            {
                if (!snapshot.IsIntact)
                {
                    LogBrokenSchemaChain(logger, tenant.Value, snapshot.SchemaName, snapshot.Problem);
                    outcomes.Add(new ChainSealResult(
                        snapshot.ChainId,
                        snapshot.SchemaName,
                        SealOutcome.Broken,
                        null,
                        snapshot.Problem));
                    continue;
                }

                if (snapshot.EntryCount <= 0)
                {
                    outcomes.Add(new ChainSealResult(snapshot.ChainId, snapshot.SchemaName, SealOutcome.UpToDate));
                    continue;
                }

                try
                {
                    (SealOutcome outcome, AuditCheckpointEnvelope? envelope) = await SealChainAsync(
                        tenant,
                        snapshot.ChainId,
                        snapshot.EntryCount,
                        snapshot.FinalDigest,
                        KernelTimestamps.ToStoredPrecision(snapshot.CutoffAtUtc),
                        cancellationToken).ConfigureAwait(false);

                    outcomes.Add(new ChainSealResult(snapshot.ChainId, snapshot.SchemaName, outcome, envelope));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogExternalChainSealFailed(logger, tenant.Value, snapshot.SchemaName, snapshot.ChainId, ex);
                    outcomes.Add(new ChainSealResult(
                        snapshot.ChainId,
                        snapshot.SchemaName,
                        SealOutcome.Failed,
                        null,
                        ex.Message));
                }
            }
        }

        return outcomes;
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

        Guid checkpointId = ComputeDeterministicCheckpointId(tenant, chainId, entryCount, finalDigest);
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
        // On an idempotent retry (e.g., S3 412 after a prior DB insert failure), custody returns the already-stored
        // envelope so the database row matches WORM custody byte-for-byte (sealed_at, key_id, and signature).
        if (envelope is not null && custodySink is not null)
        {
            envelope = await custodySink.PublishAsync(envelope, cancellationToken).ConfigureAwait(false);
        }

        Guid persistedId = envelope?.CheckpointId ?? checkpointId;
        DateTimeOffset persistedSealedAt = envelope is not null
            ? KernelTimestamps.ToStoredPrecision(envelope.SealedAtUtc)
            : sealedAt;
        string persistedSealedBy = envelope?.SealedBy ?? SealerActorId;

        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.audit_chain_seals (
                id, tenant_id, sequence, hash, sealed_at, sealed_by,
                chain_id, cutoff_at_utc, key_id, algorithm, envelope_version, signature_base64)
            VALUES (
                {persistedId}, {tenant.Value}, {entryCount}, {finalDigest}, {persistedSealedAt}, {persistedSealedBy},
                {envelope?.ChainId ?? chainId}, {envelope?.CutoffAtUtc ?? cutoffAt}, {envelope?.KeyId}, {envelope?.Algorithm}, {envelope?.EnvelopeVersion}, {envelope?.SignatureBase64})
            ON CONFLICT (tenant_id, chain_id, sequence) DO NOTHING
            """,
            cancellationToken).ConfigureAwait(false);

        return inserted == 1 ? (SealOutcome.Sealed, envelope) : (SealOutcome.UpToDate, null);
    }

    /// <summary>
    /// Seals every tenant's chain, one tenant at a time, each through a connection scoped to that tenant (ADR-2250
    /// rule 3). A tenant with no chain yet is up to date. Transient faults on one tenant are logged and isolated so
    /// remaining tenants continue to be sealed.
    /// </summary>
    public async Task<IReadOnlyList<SealResult>> SealAllAsync(CancellationToken cancellationToken)
    {
        EnsureSignerConfigured();

        var tenants = await contextFactory.ListTenantsAsync(cancellationToken).ConfigureAwait(false);

        var results = new List<SealResult>(tenants.Count);
        foreach (var tenant in tenants)
        {
            try
            {
                results.Add(await SealAsync(tenant, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogTenantSealingFailed(logger, tenant.Value, ex);
                results.Add(new SealResult(
                    tenant,
                    SealOutcome.Failed,
                    AuditChainVerification.Broken(0, KernelAuditHash.Genesis, 0, ex.Message)));
            }
        }

        return results;
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "Audit chain for tenant {Tenant} is broken at sequence {Sequence}: {Problem}. It was not sealed.")]
    private static partial void LogBrokenChain(ILogger logger, Guid tenant, long? sequence, string? problem);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Audit chain for tenant {Tenant} schema {SchemaName} is broken: {Problem}. It was not sealed.")]
    private static partial void LogBrokenSchemaChain(ILogger logger, Guid tenant, string schemaName, string? problem);

    [LoggerMessage(Level = LogLevel.Error, Message = "External audit chain source {SourceName} failed for tenant {Tenant}; continuing with remaining sources and tenants.")]
    private static partial void LogExternalSourceFailed(ILogger logger, Guid tenant, string sourceName, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to seal external audit chain {ChainId} for tenant {Tenant} schema {SchemaName}; continuing with remaining chains.")]
    private static partial void LogExternalChainSealFailed(ILogger logger, Guid tenant, string schemaName, string chainId, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Audit chain sealing failed for tenant {Tenant}; continuing with remaining tenants.")]
    private static partial void LogTenantSealingFailed(ILogger logger, Guid tenant, Exception exception);
}
