using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Kernel.Security;

namespace Cadence.Core.GxP.Audit;

/// <summary>Input record for appending an immutable Merkle-chained GxP audit entry.</summary>
/// <param name="TenantId">Strongly-typed tenant scope identifier.</param>
/// <param name="ActorId">Authenticated non-system actor identifier.</param>
/// <param name="Action">Mutation action verb (e.g. <c>CREATE</c>, <c>UPDATE</c>, <c>SIGN</c>).</param>
/// <param name="EntityName">Logical entity type name.</param>
/// <param name="EntityKey">Logical entity key or identifier.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
/// <param name="PayloadJson">Canonical serialized change payload.</param>
/// <param name="OccurredAtUtc">Injected UTC timestamp for the event.</param>
public sealed record GxPAuditEntryInput(
    ClinicalTenantId TenantId,
    string ActorId,
    string Action,
    string EntityName,
    string EntityKey,
    string ReasonForChange,
    string PayloadJson,
    DateTimeOffset OccurredAtUtc);

/// <summary>Immutable Merkle-chained GxP audit trail entry.</summary>
/// <param name="EntryId">Unique UUIDv7 entry identifier.</param>
/// <param name="TenantId">Strongly-typed tenant scope identifier.</param>
/// <param name="ActorId">Authenticated actor identifier.</param>
/// <param name="Action">Mutation action verb.</param>
/// <param name="EntityName">Logical entity type name.</param>
/// <param name="EntityKey">Logical entity key or identifier.</param>
/// <param name="ReasonForChange">Recorded reason for change.</param>
/// <param name="PredecessorHash">SHA-256 hash of the preceding chain entry or <c>GENESIS</c>.</param>
/// <param name="BlockHash">SHA-256 hash of this entry including tenant, actor, reason, payload, and predecessor.</param>
/// <param name="OccurredAtUtc">Normalized UTC timestamp (microsecond precision).</param>
public sealed record GxPAuditChainEntry(
    Guid EntryId,
    ClinicalTenantId TenantId,
    string ActorId,
    string Action,
    string EntityName,
    string EntityKey,
    string ReasonForChange,
    string PredecessorHash,
    string BlockHash,
    DateTimeOffset OccurredAtUtc);

/// <summary>Result of verifying a tenant or entity Merkle audit chain.</summary>
/// <param name="IsValid">True when every entry in the chain links cleanly and matches its recomputed SHA-256 hash.</param>
/// <param name="VerifiedCount">Number of entries verified.</param>
/// <param name="FailureReason">Diagnostic reason when <paramref name="IsValid"/> is false; otherwise null.</param>
public sealed record GxPAuditVerificationResult(
    bool IsValid,
    int VerifiedCount,
    string? FailureReason);

/// <summary>Append-only Merkle-chained 21 CFR Part 11 audit service for GxP modules.</summary>
public interface IGxPMerkleAuditService
{
    /// <summary>Appends a new immutable audit entry to the tenant's hash chain.</summary>
    /// <param name="input">Audit entry input fields.</param>
    /// <returns>The persisted chain entry with computed <see cref="GxPAuditChainEntry.BlockHash"/>.</returns>
    GxPAuditChainEntry Append(GxPAuditEntryInput input);

    /// <summary>
    /// Appends an entry with the audited product write that is open on the current async flow, so both commit or roll
    /// back together. Appends immediately when no write is open.
    /// </summary>
    /// <param name="input">Audit entry input fields.</param>
    void AppendWithActiveWrite(GxPAuditEntryInput input);

    /// <summary>Returns the ordered audit chain entries for <paramref name="tenantId"/> and optional <paramref name="entityName"/>.</summary>
    /// <param name="tenantId">Tenant scope identifier.</param>
    /// <param name="entityName">Optional entity name filter.</param>
    IReadOnlyList<GxPAuditChainEntry> GetChain(ClinicalTenantId tenantId, string? entityName = null);

    /// <summary>Verifies cryptographic integrity of the hash chain for <paramref name="tenantId"/> and optional <paramref name="entityName"/>.</summary>
    /// <param name="tenantId">Tenant scope identifier.</param>
    /// <param name="entityName">Optional entity name filter.</param>
    GxPAuditVerificationResult VerifyChain(ClinicalTenantId tenantId, string? entityName = null);

    /// <summary>Asynchronously appends a new immutable audit entry to the tenant's hash chain.</summary>
    Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Append(input));
    }

    /// <summary>Asynchronously returns the ordered audit chain entries for <paramref name="tenantId"/> and optional <paramref name="entityName"/>.</summary>
    Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(GetChain(tenantId, entityName));
    }

    /// <summary>Asynchronously verifies cryptographic integrity of the hash chain for <paramref name="tenantId"/> and optional <paramref name="entityName"/>.</summary>
    Task<GxPAuditVerificationResult> VerifyChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(VerifyChain(tenantId, entityName));
    }
}

/// <summary>
/// Schema-bound, async-first Merkle-chained 21 CFR Part 11 audit service scoped strictly to
/// <typeparamref name="TContext"/>'s isolated PostgreSQL schema (<c>&lt;schema&gt;.audit_log_entries</c>).
/// </summary>
/// <typeparam name="TContext">Dedicated <see cref="GxPModuleDbContext"/> owning the target product or Core schema.</typeparam>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Major Code Smell", "S2326:Unused type parameters should be removed", Justification = "Marker generic parameter binds DI registration to a specific GxPModuleDbContext schema.")]
public interface IGxPMerkleAuditService<TContext>
    where TContext : GxPModuleDbContext
{
    /// <summary>
    /// Asynchronously appends a new immutable audit entry to <typeparamref name="TContext"/>'s schema-local hash chain and
    /// commits it in its own transaction. Use only for a denial or failure that stores nothing: an entry that describes a
    /// state change must use <see cref="StageAppendAsync"/> so both commit or roll back together.
    /// </summary>
    Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stages a new immutable audit entry directly on the caller's active <typeparamref name="TContext"/>
    /// without opening a separate scope or transaction, so it commits or rolls back atomically with
    /// the caller's <c>ExecuteGxPProductWriteAsync</c> unit of work.
    /// </summary>
    /// <param name="db">Active <typeparamref name="TContext"/> participating in the caller's write transaction.</param>
    /// <param name="input">Audit entry input fields.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>The staged chain entry with computed <see cref="GxPAuditChainEntry.BlockHash"/>.</returns>
    Task<GxPAuditChainEntry> StageAppendAsync(
        TContext db,
        GxPAuditEntryInput input,
        CancellationToken cancellationToken = default);

    /// <summary>Asynchronously returns the ordered audit chain entries in <typeparamref name="TContext"/> for <paramref name="tenantId"/>.</summary>
    Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default);

    /// <summary>Asynchronously verifies cryptographic integrity of the hash chain in <typeparamref name="TContext"/> for <paramref name="tenantId"/>.</summary>
    Task<GxPAuditVerificationResult> VerifyChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default);
}

internal sealed class InMemoryGxPMerkleAuditService<TContext> : IGxPMerkleAuditService<TContext>
    where TContext : GxPModuleDbContext
{
    private readonly InMemoryGxPMerkleAuditService _inner = new();

    public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_inner.Append(input));
    }

    public Task<GxPAuditChainEntry> StageAppendAsync(
        TContext db,
        GxPAuditEntryInput input,
        CancellationToken cancellationToken = default) =>
        AppendAsync(input, cancellationToken);

    public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_inner.GetChain(tenantId, entityName));
    }

    public Task<GxPAuditVerificationResult> VerifyChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_inner.VerifyChain(tenantId, entityName));
    }
}

internal sealed class InMemoryGxPMerkleAuditService : IGxPMerkleAuditService
{
    private const string GenesisHash = AuditLogEntry.GenesisPredecessorHash;

    private sealed record StoredEntry(GxPAuditChainEntry Entry, string PayloadJson);

    private readonly ConcurrentDictionary<string, List<StoredEntry>> _chains = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _locks = new(StringComparer.Ordinal);

    public void AppendWithActiveWrite(GxPAuditEntryInput input)
    {
        if (TransactionWriteEnlistmentAmbient.Current is { } write)
        {
            write.EnlistBeforeCommit(static (_, _, _) => Task.CompletedTask, onCommitted: () => Append(input));
            return;
        }

        Append(input);
    }

    public GxPAuditChainEntry Append(GxPAuditEntryInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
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

        string chainKey = ChainKey(input.TenantId, input.EntityName);
        object gate = _locks.GetOrAdd(chainKey, static _ => new object());

        lock (gate)
        {
            List<StoredEntry> list = _chains.GetOrAdd(chainKey, static _ => []);
            string predecessor = list.Count == 0 ? GenesisHash : list[^1].Entry.BlockHash;
            DateTimeOffset normalizedUtc = NormalizeToMicroseconds(input.OccurredAtUtc);
            string payloadJson = input.PayloadJson ?? string.Empty;
            string actorId = input.ActorId.Trim();
            string action = input.Action.Trim();
            string entityName = input.EntityName.Trim();
            string entityKey = input.EntityKey.Trim();
            string reason = input.ReasonForChange.Trim();

            string blockHash = ComputeHash(
                predecessor,
                input.TenantId,
                actorId,
                action,
                entityName,
                entityKey,
                reason,
                payloadJson,
                normalizedUtc);

            var entry = new GxPAuditChainEntry(
                Guid.CreateVersion7(),
                input.TenantId,
                actorId,
                action,
                entityName,
                entityKey,
                reason,
                predecessor,
                blockHash,
                normalizedUtc);

            list.Add(new StoredEntry(entry, payloadJson));
            return entry;
        }
    }

    public IReadOnlyList<GxPAuditChainEntry> GetChain(ClinicalTenantId tenantId, string? entityName = null)
    {
        if (tenantId.IsEmpty)
        {
            return [];
        }

        if (!string.IsNullOrWhiteSpace(entityName))
        {
            string key = ChainKey(tenantId, entityName);
            object gate = _locks.GetOrAdd(key, static _ => new object());
            lock (gate)
            {
                return _chains.TryGetValue(key, out List<StoredEntry>? entries)
                    ? entries.Select(static s => s.Entry).ToArray()
                    : [];
            }
        }

        string tenantPrefix = $"{tenantId.Value:D}|";
        var combined = new List<GxPAuditChainEntry>();
        foreach (string key in _chains.Keys.Where(k => k.StartsWith(tenantPrefix, StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal))
        {
            object gate = _locks.GetOrAdd(key, static _ => new object());
            lock (gate)
            {
                if (_chains.TryGetValue(key, out List<StoredEntry>? entries))
                {
                    combined.AddRange(entries.Select(static s => s.Entry));
                }
            }
        }

        return combined;
    }

    public GxPAuditVerificationResult VerifyChain(ClinicalTenantId tenantId, string? entityName = null)
    {
        if (tenantId.IsEmpty)
        {
            return new GxPAuditVerificationResult(false, 0, "TenantId must be non-empty.");
        }

        string[] keys = !string.IsNullOrWhiteSpace(entityName)
            ? [ChainKey(tenantId, entityName)]
            : [.. _chains.Keys.Where(k => k.StartsWith($"{tenantId.Value:D}|", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal)];

        int totalVerified = 0;
        foreach (string key in keys)
        {
            object gate = _locks.GetOrAdd(key, static _ => new object());
            lock (gate)
            {
                if (!_chains.TryGetValue(key, out List<StoredEntry>? entries) || entries.Count == 0)
                {
                    continue;
                }

                string expectedPredecessor = GenesisHash;
                for (int i = 0; i < entries.Count; i++)
                {
                    StoredEntry stored = entries[i];
                    GxPAuditChainEntry entry = stored.Entry;
                    if (!string.Equals(entry.PredecessorHash, expectedPredecessor, StringComparison.Ordinal))
                    {
                        return new GxPAuditVerificationResult(
                            false,
                            totalVerified,
                            $"Predecessor hash mismatch at entry {entry.EntryId} (index {i}).");
                    }

                    string recomputed = ComputeHash(
                        entry.PredecessorHash,
                        entry.TenantId,
                        entry.ActorId,
                        entry.Action,
                        entry.EntityName,
                        entry.EntityKey,
                        entry.ReasonForChange,
                        stored.PayloadJson,
                        entry.OccurredAtUtc);

                    if (!string.Equals(entry.BlockHash, recomputed, StringComparison.Ordinal))
                    {
                        return new GxPAuditVerificationResult(
                            false,
                            totalVerified,
                            $"Block hash mismatch at entry {entry.EntryId} (index {i}).");
                    }

                    expectedPredecessor = entry.BlockHash;
                    totalVerified++;
                }
            }
        }

        return new GxPAuditVerificationResult(true, totalVerified, null);
    }

    private static string ChainKey(ClinicalTenantId tenantId, string entityName) =>
        $"{tenantId.Value:D}|{entityName.Trim()}";

    private static DateTimeOffset NormalizeToMicroseconds(DateTimeOffset value)
    {
        DateTimeOffset utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % 10), TimeSpan.Zero);
    }

    private static string ComputeHash(
        string predecessorHash,
        ClinicalTenantId tenantId,
        string actorId,
        string action,
        string entityName,
        string entityKey,
        string reasonForChange,
        string payloadJson,
        DateTimeOffset occurredAtUtc)
    {
        string raw = $"{predecessorHash}|{tenantId.Value:D}|{actorId}|{action}|{entityName}|{entityKey}|{reasonForChange}|{payloadJson}|{occurredAtUtc:O}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(hash);
    }
}
