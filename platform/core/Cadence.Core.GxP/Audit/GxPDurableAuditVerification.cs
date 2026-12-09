using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Audit;

/// <summary>Canonical verification status values for durable GxP audit chain verification.</summary>
public static class GxPAuditVerificationStatus
{
    /// <summary>One or more durable audit entries exist and every chain link and seal is intact.</summary>
    public const string Verified = "verified";

    /// <summary>No audit entries have been persisted yet for the tenant; never reported as verified.</summary>
    public const string UninitializedEmpty = "uninitialized_empty";

    /// <summary>A hash mismatch, missing sequence, or seal discrepancy was detected.</summary>
    public const string Tampered = "tampered";
}

/// <summary>
/// Structured result of durable PostgreSQL audit chain verification across Kernel seals and product audit ledgers.
/// </summary>
/// <param name="Verified">True only when status is <see cref="GxPAuditVerificationStatus.Verified"/>.</param>
/// <param name="Status">Structured state (<c>verified</c>, <c>uninitialized_empty</c>, or <c>tampered</c>).</param>
/// <param name="Message">Human-readable verification summary or tamper diagnostic.</param>
/// <param name="VerifiedCount">Total number of verified durable audit entries.</param>
/// <param name="LatestSealSequence">Highest verified sequence anchored in <c>kernel.audit_chain_seals</c>.</param>
/// <param name="MerkleRootSha256">RFC 6962 SHA-256 Merkle root over verified audit entries.</param>
/// <param name="VerifiedAtUtc">UTC timestamp recorded from the injected clock.</param>
/// <param name="BrokenAtSequence">Optional sequence number where tampering or truncation was detected.</param>
/// <param name="FailureReason">Diagnostic reason when verification failed; otherwise null.</param>
/// <param name="KernelEntriesVerified">Number of entries verified in <c>kernel.audit_entries</c>.</param>
/// <param name="AssureEntriesVerified">Number of entries verified in <c>assure.audit_log_entries</c>.</param>
public sealed record GxPDurableAuditVerificationResult(
    bool Verified,
    string Status,
    string Message,
    long VerifiedCount,
    long LatestSealSequence,
    string MerkleRootSha256,
    DateTimeOffset VerifiedAtUtc,
    long? BrokenAtSequence = null,
    string? FailureReason = null,
    long KernelEntriesVerified = 0,
    long AssureEntriesVerified = 0);

/// <summary>
/// Asynchronous durable verifier for PostgreSQL-backed GxP audit chains and Kernel seals.
/// </summary>
public interface IGxPDurableAuditVerifier
{
    /// <summary>Verifies durable audit chain integrity for <paramref name="tenantId"/>.</summary>
    /// <param name="tenantId">Tenant scope identifier.</param>
    /// <param name="entityName">Optional module entity filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPDurableAuditVerificationResult> VerifyAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// PostgreSQL-backed <see cref="IGxPMerkleAuditService"/> operating strictly within a single
/// <typeparamref name="TContext"/> module schema (<c>audit_log_entries</c>) with zero cross-schema SQL joins.
/// </summary>
/// <typeparam name="TContext">Dedicated <see cref="GxPModuleDbContext"/> owning the target schema.</typeparam>
public sealed class PostgresGxPMerkleAuditService<TContext>(IServiceScopeFactory scopeFactory) : IGxPMerkleAuditService
    where TContext : GxPModuleDbContext
{
    private const string GenesisHash = "GENESIS";
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

    /// <inheritdoc />
    public GxPAuditChainEntry Append(GxPAuditEntryInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ValidateInput(input);

        using IServiceScope scope = _scopeFactory.CreateScope();
        TContext db = scope.ServiceProvider.GetRequiredService<TContext>();

        string entityName = input.EntityName.Trim();
        string actorId = input.ActorId.Trim();
        string action = input.Action.Trim();
        string entityKey = input.EntityKey.Trim();
        string reason = input.ReasonForChange.Trim();
        string payloadJson = input.PayloadJson ?? string.Empty;
        DateTime normalizedUtc = AuditLogEntry.NormalizeTimestamp(input.OccurredAtUtc.UtcDateTime);

        List<AuditLogEntry> existing = db.AuditLogEntries.AsNoTracking()
            .Where(e => EF.Property<ClinicalTenantId>(e, StandaloneTenantModelExtensions.TenantPropertyName) == input.TenantId
                && e.EntityName == entityName)
            .OrderBy(e => e.VersionIndex)
            .ThenBy(e => e.Timestamp)
            .ThenBy(e => e.Id)
            .ToList();

        string predecessor = existing.Count == 0 ? GenesisHash : existing[^1].BlockHash;
        long nextVersion = existing.Count == 0 ? 1L : existing[^1].VersionIndex + 1L;
        string blockHash = AuditLogEntry.ComputeBlockHash(
            entityName,
            entityKey,
            action,
            normalizedUtc,
            actorId,
            nextVersion,
            payloadJson,
            predecessor);

        Guid entryId = Guid.CreateVersion7();
        var record = new AuditLogEntry
        {
            Id = entryId,
            EntityName = entityName,
            EntityId = entityKey,
            Action = action,
            Timestamp = normalizedUtc,
            UserId = actorId,
            ReasonForChange = reason,
            VersionIndex = nextVersion,
            ChangesJson = payloadJson,
            PredecessorHash = predecessor,
            BlockHash = blockHash,
        };

        db.ExecuteGxPProductWriteAsync(_ =>
        {
            db.AuditLogEntries.Add(record);
            db.Entry(record).Property(StandaloneTenantModelExtensions.TenantPropertyName).CurrentValue = input.TenantId;
            return Task.FromResult(0);
        }).GetAwaiter().GetResult();

        return ToChainEntry(record, input.TenantId);
    }

    /// <inheritdoc />
    public IReadOnlyList<GxPAuditChainEntry> GetChain(ClinicalTenantId tenantId, string? entityName = null)
    {
        if (tenantId.IsEmpty)
        {
            return [];
        }

        using IServiceScope scope = _scopeFactory.CreateScope();
        TContext db = scope.ServiceProvider.GetRequiredService<TContext>();

        IQueryable<AuditLogEntry> query = db.AuditLogEntries.AsNoTracking()
            .Where(e => EF.Property<ClinicalTenantId>(e, StandaloneTenantModelExtensions.TenantPropertyName) == tenantId);

        if (!string.IsNullOrWhiteSpace(entityName))
        {
            string trimmed = entityName.Trim();
            query = query.Where(e => e.EntityName == trimmed);
        }

        return query
            .OrderBy(e => e.EntityName)
            .ThenBy(e => e.VersionIndex)
            .ThenBy(e => e.Timestamp)
            .ThenBy(e => e.Id)
            .AsEnumerable()
            .Select(e => ToChainEntry(e, tenantId))
            .ToArray();
    }

    /// <inheritdoc />
    public GxPAuditVerificationResult VerifyChain(ClinicalTenantId tenantId, string? entityName = null)
    {
        if (tenantId.IsEmpty)
        {
            return new GxPAuditVerificationResult(false, 0, "TenantId must be non-empty.");
        }

        using IServiceScope scope = _scopeFactory.CreateScope();
        TContext db = scope.ServiceProvider.GetRequiredService<TContext>();
        return VerifyDbContextChain(db, tenantId, entityName);
    }

    /// <summary>Verifies every entity hash chain inside <paramref name="db"/> for <paramref name="tenantId"/>.</summary>
    public static GxPAuditVerificationResult VerifyDbContextChain(
        GxPModuleDbContext db,
        ClinicalTenantId tenantId,
        string? entityName = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (tenantId.IsEmpty)
        {
            return new GxPAuditVerificationResult(false, 0, "TenantId must be non-empty.");
        }

        IQueryable<AuditLogEntry> query = db.AuditLogEntries.AsNoTracking()
            .Where(e => EF.Property<ClinicalTenantId>(e, StandaloneTenantModelExtensions.TenantPropertyName) == tenantId);

        if (!string.IsNullOrWhiteSpace(entityName))
        {
            string trimmed = entityName.Trim();
            query = query.Where(e => e.EntityName == trimmed);
        }

        List<AuditLogEntry> rows = query
            .OrderBy(e => e.EntityName)
            .ThenBy(e => e.VersionIndex)
            .ThenBy(e => e.Timestamp)
            .ThenBy(e => e.Id)
            .ToList();

        if (rows.Count == 0)
        {
            return new GxPAuditVerificationResult(
                false,
                0,
                "Audit ledger is uninitialized (0 persisted entries).");
        }

        int totalVerified = 0;
        foreach (IGrouping<string, AuditLogEntry> group in rows.GroupBy(static r => r.EntityName, StringComparer.Ordinal))
        {
            string expectedPredecessor = GenesisHash;
            int index = 0;
            foreach (AuditLogEntry entry in group)
            {
                if (!string.Equals(entry.PredecessorHash, expectedPredecessor, StringComparison.Ordinal))
                {
                    return new GxPAuditVerificationResult(
                        false,
                        totalVerified,
                        $"Predecessor hash mismatch for {entry.EntityName} at entry {entry.Id} (sequence {index + 1}).");
                }

                DateTime normalized = AuditLogEntry.NormalizeTimestamp(entry.Timestamp);
                string recomputed = AuditLogEntry.ComputeBlockHash(
                    entry.EntityName,
                    entry.EntityId,
                    entry.Action,
                    normalized,
                    entry.UserId,
                    entry.VersionIndex,
                    entry.ChangesJson,
                    entry.PredecessorHash);

                if (!string.Equals(entry.BlockHash, recomputed, StringComparison.Ordinal))
                {
                    return new GxPAuditVerificationResult(
                        false,
                        totalVerified,
                        $"Block hash mismatch for {entry.EntityName} at entry {entry.Id} (sequence {index + 1}).");
                }

                expectedPredecessor = entry.BlockHash;
                totalVerified++;
                index++;
            }
        }

        return new GxPAuditVerificationResult(true, totalVerified, null);
    }

    private static void ValidateInput(GxPAuditEntryInput input)
    {
        if (input.TenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(input));
        }

        if (string.IsNullOrWhiteSpace(input.ActorId)
            || string.Equals(input.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("ActorId must be a non-empty authenticated identity and never 'system'.", nameof(input));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(input.Action);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.EntityName);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.EntityKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.ReasonForChange);
    }

    private static GxPAuditChainEntry ToChainEntry(AuditLogEntry entry, ClinicalTenantId tenantId)
    {
        DateTime utc = DateTime.SpecifyKind(AuditLogEntry.NormalizeTimestamp(entry.Timestamp), DateTimeKind.Utc);
        return new GxPAuditChainEntry(
            entry.Id,
            tenantId,
            entry.UserId,
            entry.Action,
            entry.EntityName,
            entry.EntityId,
            entry.ReasonForChange,
            entry.PredecessorHash,
            entry.BlockHash,
            new DateTimeOffset(utc, TimeSpan.Zero));
    }
}

/// <summary>
/// Default fallback verifier when Kernel PostgreSQL persistence is not registered (e.g., isolated unit tests).
/// Never reports <c>verified: true</c> on an empty chain.
/// </summary>
internal sealed class FallbackGxPDurableAuditVerifier(
    IGxPMerkleAuditService auditService,
    IGxPClock clock) : IGxPDurableAuditVerifier
{
    public Task<GxPDurableAuditVerificationResult> VerifyAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset verifiedAt = clock.UtcNow;
        IReadOnlyList<GxPAuditChainEntry> entries = auditService.GetChain(tenantId, entityName);
        GxPAuditVerificationResult chain = auditService.VerifyChain(tenantId, entityName);
        string merkleRoot = Rfc6962MerkleTree.ComputeRoot(entries.Select(static e => e.BlockHash).ToArray());

        if (!chain.IsValid)
        {
            string status = entries.Count == 0
                ? GxPAuditVerificationStatus.UninitializedEmpty
                : GxPAuditVerificationStatus.Tampered;
            return Task.FromResult(new GxPDurableAuditVerificationResult(
                Verified: false,
                Status: status,
                Message: chain.FailureReason ?? "Audit integrity check failed.",
                VerifiedCount: chain.VerifiedCount,
                LatestSealSequence: 0,
                MerkleRootSha256: merkleRoot,
                VerifiedAtUtc: verifiedAt,
                BrokenAtSequence: status == GxPAuditVerificationStatus.Tampered ? chain.VerifiedCount + 1 : null,
                FailureReason: chain.FailureReason,
                KernelEntriesVerified: 0,
                AssureEntriesVerified: chain.VerifiedCount));
        }

        if (chain.VerifiedCount == 0)
        {
            return Task.FromResult(new GxPDurableAuditVerificationResult(
                Verified: false,
                Status: GxPAuditVerificationStatus.UninitializedEmpty,
                Message: "Audit ledger is uninitialized (0 entries). Verification requires at least one persisted audit entry.",
                VerifiedCount: 0,
                LatestSealSequence: 0,
                MerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                VerifiedAtUtc: verifiedAt,
                BrokenAtSequence: null,
                FailureReason: "No audit entries have been persisted for this tenant."));
        }

        return Task.FromResult(new GxPDurableAuditVerificationResult(
            Verified: true,
            Status: GxPAuditVerificationStatus.Verified,
            Message: $"Verified {chain.VerifiedCount} GxP audit entries with intact sequential chaining.",
            VerifiedCount: chain.VerifiedCount,
            LatestSealSequence: chain.VerifiedCount,
            MerkleRootSha256: merkleRoot,
            VerifiedAtUtc: verifiedAt,
            KernelEntriesVerified: 0,
            AssureEntriesVerified: chain.VerifiedCount));
    }
}
