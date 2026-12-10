using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Cadence.Core.GxP.Audit;

/// <summary>Detailed outcome of cryptographic linked-list verification of a single <see cref="GxPModuleDbContext"/>.</summary>
/// <param name="Result">Pass/fail verification summary.</param>
/// <param name="OrderedBlockHashes">Block hashes in verified cryptographic linked-list order.</param>
/// <param name="IsEmpty">True only when the ledger query completed and returned zero rows.</param>
public sealed record GxPAuditChainVerificationOutcome(
    GxPAuditVerificationResult Result,
    IReadOnlyList<string> OrderedBlockHashes,
    bool IsEmpty);

/// <summary>
/// Cryptographic linked-list (<c>PredecessorHash -&gt; BlockHash</c>) verifier for <see cref="GxPModuleDbContext"/>
/// audit ledgers. Reconstructs every <c>(tenant_id, EntityName)</c> chain from its unique genesis row and rejects
/// duplicate genesis rows, forks, cycles, orphan rows, and hash mismatches.
/// </summary>
public static class GxPAuditChainVerifier
{
    /// <summary>Asynchronously verifies every entity hash chain inside <paramref name="db"/> for <paramref name="tenantId"/>.</summary>
    public static async Task<GxPAuditChainVerificationOutcome> VerifyDbContextChainAsync(
        GxPModuleDbContext db,
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (tenantId.IsEmpty)
        {
            return new GxPAuditChainVerificationOutcome(
                new GxPAuditVerificationResult(false, 0, "TenantId must be non-empty."),
                [],
                IsEmpty: false);
        }

        IQueryable<AuditLogEntry> query = db.AuditLogEntries.AsNoTracking()
            .Where(e => EF.Property<ClinicalTenantId>(e, StandaloneTenantModelExtensions.TenantPropertyName) == tenantId);

        if (!string.IsNullOrWhiteSpace(entityName))
        {
            string trimmed = entityName.Trim();
            query = query.Where(e => e.EntityName == trimmed);
        }

        List<AuditLogEntry> rows;
        try
        {
            rows = await query
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName)
        {
            return new GxPAuditChainVerificationOutcome(
                new GxPAuditVerificationResult(false, 0, $"Audit ledger schema '{db.SchemaName}' is not initialized."),
                [],
                IsEmpty: false);
        }

        return VerifyRows(rows);
    }

    /// <summary>Synchronously verifies every entity hash chain inside <paramref name="db"/> for <paramref name="tenantId"/>.</summary>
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

        List<AuditLogEntry> rows;
        try
        {
            rows = query.ToList();
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName)
        {
            return new GxPAuditVerificationResult(false, 0, $"Audit ledger schema '{db.SchemaName}' is not initialized.");
        }

        return VerifyRows(rows).Result;
    }

    /// <summary>Verifies an in-memory set of <see cref="AuditLogEntry"/> rows using linked-list reconstruction per entity.</summary>
    public static GxPAuditChainVerificationOutcome VerifyRows(IReadOnlyList<AuditLogEntry> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            return new GxPAuditChainVerificationOutcome(
                new GxPAuditVerificationResult(false, 0, "Audit ledger is uninitialized (0 persisted entries)."),
                [],
                IsEmpty: true);
        }

        var orderedHashes = new List<string>(rows.Count);
        int totalVerified = 0;

        IEnumerable<IGrouping<string, AuditLogEntry>> groups = rows
            .GroupBy(static r => r.EntityName, StringComparer.Ordinal)
            .OrderBy(static g => g.Key, StringComparer.Ordinal);

        foreach (IGrouping<string, AuditLogEntry> group in groups)
        {
            List<AuditLogEntry> entries = [.. group];
            List<AuditLogEntry> genesisEntries = entries
                .Where(static e => IsGenesisPredecessor(e.PredecessorHash))
                .ToList();

            if (genesisEntries.Count == 0)
            {
                return new GxPAuditChainVerificationOutcome(
                    new GxPAuditVerificationResult(
                        false,
                        totalVerified,
                        $"Missing genesis entry (cycle or orphan chain) for {group.Key}."),
                    orderedHashes,
                    IsEmpty: false);
            }

            if (genesisEntries.Count > 1)
            {
                return new GxPAuditChainVerificationOutcome(
                    new GxPAuditVerificationResult(
                        false,
                        totalVerified,
                        $"Duplicate genesis entries (chain fork) detected for {group.Key} ({genesisEntries.Count} genesis rows)."),
                    orderedHashes,
                    IsEmpty: false);
            }

            var byPredecessor = new Dictionary<string, AuditLogEntry>(entries.Count, StringComparer.Ordinal);
            foreach (AuditLogEntry entry in entries)
            {
                if (IsGenesisPredecessor(entry.PredecessorHash))
                {
                    continue;
                }

                if (!byPredecessor.TryAdd(entry.PredecessorHash, entry))
                {
                    return new GxPAuditChainVerificationOutcome(
                        new GxPAuditVerificationResult(
                            false,
                            totalVerified,
                            $"Chain fork detected for {group.Key}: duplicate predecessor hash '{entry.PredecessorHash}'."),
                        orderedHashes,
                        IsEmpty: false);
                }
            }

            var visited = new HashSet<Guid>();
            AuditLogEntry? current = genesisEntries[0];
            int sequence = 0;

            while (current is not null)
            {
                if (!visited.Add(current.Id))
                {
                    return new GxPAuditChainVerificationOutcome(
                        new GxPAuditVerificationResult(
                            false,
                            totalVerified,
                            $"Cycle detected in audit chain for {group.Key} at entry {current.Id}."),
                        orderedHashes,
                        IsEmpty: false);
                }

                DateTime normalized = AuditLogEntry.NormalizeTimestamp(current.Timestamp);
                string recomputed = AuditLogEntry.ComputeBlockHash(
                    current.EntityName,
                    current.EntityId,
                    current.Action,
                    normalized,
                    current.UserId,
                    current.VersionIndex,
                    current.ChangesJson,
                    current.PredecessorHash);

                if (!string.Equals(current.BlockHash, recomputed, StringComparison.Ordinal))
                {
                    return new GxPAuditChainVerificationOutcome(
                        new GxPAuditVerificationResult(
                            false,
                            totalVerified,
                            $"Block hash mismatch for {current.EntityName} at entry {current.Id} (sequence {sequence + 1})."),
                        orderedHashes,
                        IsEmpty: false);
                }

                orderedHashes.Add(current.BlockHash);
                totalVerified++;
                sequence++;

                byPredecessor.TryGetValue(current.BlockHash, out current);
            }

            if (visited.Count != entries.Count)
            {
                int orphanCount = entries.Count - visited.Count;
                return new GxPAuditChainVerificationOutcome(
                    new GxPAuditVerificationResult(
                        false,
                        totalVerified,
                        $"Orphan or disconnected audit entries detected for {group.Key} ({orphanCount} unvisited row(s))."),
                    orderedHashes,
                    IsEmpty: false);
            }
        }

        return new GxPAuditChainVerificationOutcome(
            new GxPAuditVerificationResult(true, totalVerified, null),
            orderedHashes,
            IsEmpty: false);
    }

    internal static bool IsGenesisPredecessor(string? predecessorHash) =>
        string.Equals(predecessorHash ?? string.Empty, AuditLogEntry.GenesisPredecessorHash, StringComparison.Ordinal)
        || string.Equals(predecessorHash, AuditLogEntry.LegacyGenesisPredecessorHash, StringComparison.Ordinal);

    /// <summary>Orders rows in cryptographic linked-list order per entity (falling back to timestamp/id for any unlinked rows).</summary>
    internal static IReadOnlyList<AuditLogEntry> OrderByLinkedList(IReadOnlyList<AuditLogEntry> rows)
    {
        if (rows.Count <= 1)
        {
            return rows;
        }

        var ordered = new List<AuditLogEntry>(rows.Count);
        foreach (IGrouping<string, AuditLogEntry> group in rows
                     .GroupBy(static r => r.EntityName, StringComparer.Ordinal)
                     .OrderBy(static g => g.Key, StringComparer.Ordinal))
        {
            List<AuditLogEntry> entries = [.. group];
            var byPredecessor = new Dictionary<string, AuditLogEntry>(entries.Count, StringComparer.Ordinal);
            AuditLogEntry? genesis = null;
            foreach (AuditLogEntry entry in entries)
            {
                if (IsGenesisPredecessor(entry.PredecessorHash))
                {
                    genesis ??= entry;
                }
                else
                {
                    byPredecessor.TryAdd(entry.PredecessorHash, entry);
                }
            }

            var visited = new HashSet<Guid>();
            AuditLogEntry? current = genesis;
            while (current is not null && visited.Add(current.Id))
            {
                ordered.Add(current);
                byPredecessor.TryGetValue(current.BlockHash, out current);
            }

            if (visited.Count < entries.Count)
            {
                foreach (AuditLogEntry remaining in entries
                             .Where(e => !visited.Contains(e.Id))
                             .OrderBy(static e => e.Timestamp)
                             .ThenBy(static e => e.VersionIndex)
                             .ThenBy(static e => e.Id))
                {
                    ordered.Add(remaining);
                }
            }
        }

        return ordered;
    }
}

/// <summary>DI-registered schema metadata binding <typeparamref name="TContext"/> to its PostgreSQL schema name.</summary>
/// <typeparam name="TContext">Dedicated <see cref="GxPModuleDbContext"/>.</typeparam>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Major Code Smell", "S2326:Unused type parameters should be removed", Justification = "Marker generic parameter binds DI registration to a specific GxPModuleDbContext schema.")]
public sealed class GxPProductAuditSchema<TContext>(string schemaName)
    where TContext : GxPModuleDbContext
{
    /// <summary>Dedicated PostgreSQL schema name for <typeparamref name="TContext"/>.</summary>
    public string SchemaName { get; } = string.IsNullOrWhiteSpace(schemaName)
        ? throw new ArgumentException("Schema name must be non-empty.", nameof(schemaName))
        : schemaName.Trim();
}

/// <summary>
/// Self-registering PostgreSQL audit verifier for a single <typeparamref name="TContext"/> schema
/// with zero cross-schema SQL joins.
/// </summary>
/// <typeparam name="TContext">Dedicated <see cref="GxPModuleDbContext"/> owning the target schema.</typeparam>
public sealed class PostgresGxPProductAuditVerifier<TContext>(
    IServiceScopeFactory scopeFactory,
    GxPProductAuditSchema<TContext> schema) : IGxPProductAuditVerifier
    where TContext : GxPModuleDbContext
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

    /// <inheritdoc />
    public string SchemaName { get; } = (schema ?? throw new ArgumentNullException(nameof(schema))).SchemaName;

    /// <inheritdoc />
    public async Task<GxPSchemaAuditVerificationResult> VerifySchemaAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        TContext? db = scope.ServiceProvider.GetService<TContext>();
        if (db is null)
        {
            return new GxPSchemaAuditVerificationResult(
                SchemaName,
                Verified: false,
                Status: GxPAuditVerificationStatus.Tampered,
                VerifiedCount: 0,
                SchemaMerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                FailureReason: $"Audit DbContext '{typeof(TContext).Name}' for schema '{SchemaName}' is not registered.");
        }

        GxPAuditChainVerificationOutcome outcome = await GxPAuditChainVerifier
            .VerifyDbContextChainAsync(db, tenantId, entityName, cancellationToken)
            .ConfigureAwait(false);

        string schemaRoot = Rfc6962MerkleTree.ComputeRoot(outcome.OrderedBlockHashes);

        if (outcome.IsEmpty)
        {
            return new GxPSchemaAuditVerificationResult(
                SchemaName,
                Verified: true,
                Status: GxPAuditVerificationStatus.UninitializedEmpty,
                VerifiedCount: 0,
                SchemaMerkleRootSha256: schemaRoot);
        }

        if (!outcome.Result.IsValid)
        {
            return new GxPSchemaAuditVerificationResult(
                SchemaName,
                Verified: false,
                Status: GxPAuditVerificationStatus.Tampered,
                VerifiedCount: outcome.Result.VerifiedCount,
                SchemaMerkleRootSha256: schemaRoot,
                FailureReason: outcome.Result.FailureReason ?? $"Audit chain verification failed in schema '{SchemaName}'.");
        }

        return new GxPSchemaAuditVerificationResult(
            SchemaName,
            Verified: true,
            Status: GxPAuditVerificationStatus.Verified,
            VerifiedCount: outcome.Result.VerifiedCount,
            SchemaMerkleRootSha256: schemaRoot);
    }
}
