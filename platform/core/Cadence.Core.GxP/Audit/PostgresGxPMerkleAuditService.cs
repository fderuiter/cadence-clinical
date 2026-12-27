using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Security;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Audit;

/// <summary>
/// PostgreSQL-backed <see cref="IGxPMerkleAuditService{TContext}"/> operating strictly within a single
/// <typeparamref name="TContext"/> module schema (<c>audit_log_entries</c>) with transaction-scoped PostgreSQL
/// advisory locking (<c>pg_advisory_xact_lock</c>) and zero cross-schema SQL joins.
/// </summary>
/// <typeparam name="TContext">Dedicated <see cref="GxPModuleDbContext"/> owning the target schema.</typeparam>
public sealed class PostgresGxPMerkleAuditService<TContext>(IServiceScopeFactory scopeFactory)
    : IGxPMerkleAuditService<TContext>
    where TContext : GxPModuleDbContext
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

    /// <inheritdoc />
    public async Task<GxPAuditChainEntry> AppendAsync(
        GxPAuditEntryInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ValidateInput(input);

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        TContext db = scope.ServiceProvider.GetRequiredService<TContext>();

        return await db.ExecuteGxPProductWriteAsync(
            ct => StageAppendAsync(db, input, ct),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<GxPAuditChainEntry> StageAppendAsync(
        TContext db,
        GxPAuditEntryInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(input);
        ValidateInput(input);

        string entityName = input.EntityName.Trim();
        string actorId = input.ActorId.Trim();
        string action = input.Action.Trim();
        string entityKey = input.EntityKey.Trim();
        string reason = input.ReasonForChange.Trim();
        string payloadJson = input.PayloadJson ?? string.Empty;
        DateTime normalizedUtc = AuditLogEntry.NormalizeTimestamp(input.OccurredAtUtc.UtcDateTime);

        if (db.Database.IsNpgsql())
        {
            string lockKey = $"{db.SchemaName}|{input.TenantId.Value:D}|{entityName}";
            await db.Database
                .ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", cancellationToken)
                .ConfigureAwait(false);
        }

        AuditLogEntry? localTip = db.ChangeTracker.Entries<AuditLogEntry>()
            .Where(e => e.State == EntityState.Added
                && string.Equals(e.Entity.EntityName, entityName, StringComparison.Ordinal)
                && Equals(e.Property(StandaloneTenantModelExtensions.TenantPropertyName).CurrentValue, input.TenantId))
            .Select(static e => e.Entity)
            .OrderByDescending(static e => e.VersionIndex)
            .ThenByDescending(static e => e.Timestamp)
            .ThenByDescending(static e => e.Id)
            .FirstOrDefault();

        string predecessor;
        long nextVersion;
        if (localTip is not null)
        {
            predecessor = localTip.BlockHash;
            nextVersion = localTip.VersionIndex + 1L;
        }
        else
        {
            IQueryable<AuditLogEntry> tenantEntityEntries = db.AuditLogEntries.AsNoTracking()
                .Where(e => EF.Property<ClinicalTenantId>(e, StandaloneTenantModelExtensions.TenantPropertyName) == input.TenantId
                    && e.EntityName == entityName);

            var tip = await tenantEntityEntries
                .Where(e => !tenantEntityEntries.Any(sub => sub.PredecessorHash == e.BlockHash))
                .OrderByDescending(e => e.Timestamp)
                .ThenByDescending(e => e.VersionIndex)
                .ThenByDescending(e => e.Id)
                .Select(e => new { e.BlockHash, e.VersionIndex })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            predecessor = tip is null ? AuditLogEntry.GenesisPredecessorHash : tip.BlockHash;
            nextVersion = tip is null ? 1L : tip.VersionIndex + 1L;
        }

        string blockHash = AuditLogEntry.ComputeBlockHash(
            entityName,
            entityKey,
            action,
            normalizedUtc,
            actorId,
            nextVersion,
            payloadJson,
            predecessor);

        var record = new AuditLogEntry
        {
            Id = Guid.CreateVersion7(),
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

        db.AuditLogEntries.Add(record);
        db.Entry(record).Property(StandaloneTenantModelExtensions.TenantPropertyName).CurrentValue = input.TenantId;
        return ToChainEntry(record, input.TenantId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty)
        {
            return [];
        }

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        TContext db = scope.ServiceProvider.GetRequiredService<TContext>();

        IQueryable<AuditLogEntry> query = db.AuditLogEntries.AsNoTracking()
            .Where(e => EF.Property<ClinicalTenantId>(e, StandaloneTenantModelExtensions.TenantPropertyName) == tenantId);

        if (!string.IsNullOrWhiteSpace(entityName))
        {
            string trimmed = entityName.Trim();
            query = query.Where(e => e.EntityName == trimmed);
        }

        List<AuditLogEntry> rows = await query
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return GxPAuditChainVerifier.OrderByLinkedList(rows)
            .Select(e => ToChainEntry(e, tenantId))
            .ToArray();
    }

    /// <inheritdoc />
    public async Task<GxPAuditVerificationResult> VerifyChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty)
        {
            return new GxPAuditVerificationResult(false, 0, "TenantId must be non-empty.");
        }

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        TContext db = scope.ServiceProvider.GetRequiredService<TContext>();
        GxPAuditChainVerificationOutcome outcome = await GxPAuditChainVerifier
            .VerifyDbContextChainAsync(db, tenantId, entityName, cancellationToken)
            .ConfigureAwait(false);
        return outcome.Result;
    }

    /// <summary>Verifies every entity hash chain inside <paramref name="db"/> for <paramref name="tenantId"/>.</summary>
    public static GxPAuditVerificationResult VerifyDbContextChain(
        GxPModuleDbContext db,
        ClinicalTenantId tenantId,
        string? entityName = null) =>
        GxPAuditChainVerifier.VerifyDbContextChain(db, tenantId, entityName);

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
/// Host-level <see cref="IGxPMerkleAuditService"/> bridge backed by Core's dedicated
/// <see cref="IGxPMerkleAuditService{CoreAuditDbContext}"/> (<c>core.audit_log_entries</c>) for Core-only callers.
/// </summary>
internal sealed class CoreGxPMerkleAuditBridge(
    IGxPMerkleAuditService<CoreAuditDbContext> inner,
    IProductWriteReceiptWriter? receiptWriter = null) : IGxPMerkleAuditService
{
    private readonly IGxPMerkleAuditService<CoreAuditDbContext> _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default) =>
        _inner.AppendAsync(input, cancellationToken);

    public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default) =>
        _inner.GetChainAsync(tenantId, entityName, cancellationToken);

    public Task<GxPAuditVerificationResult> VerifyChainAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default) =>
        _inner.VerifyChainAsync(tenantId, entityName, cancellationToken);

    public GxPAuditChainEntry Append(GxPAuditEntryInput input) =>
        Task.Run(() => _inner.AppendAsync(input, CancellationToken.None)).GetAwaiter().GetResult();

    public void AppendWithActiveWrite(GxPAuditEntryInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (TransactionWriteEnlistmentAmbient.Current is not { } write)
        {
            Append(input);
            return;
        }

        write.EnlistBeforeCommit(async (connection, transaction, ct) =>
        {
            AuditLogEntry entry = await CoreAuditTransactionWriter
                .AppendAsync(connection, transaction, input, ct)
                .ConfigureAwait(false);
            if ((ProductWriteReceiptWriterAmbient.Current ?? receiptWriter) is { } writer)
            {
                await writer.RecordReceiptsAsync(
                    connection,
                    transaction,
                    [
                        new ProductWriteReceipt(
                            new TenantId(input.TenantId.Value),
                            CoreAuditDbContext.CoreSchemaName,
                            entry.EntityName,
                            entry.EntityId,
                            entry.VersionIndex,
                            entry.Action,
                            entry.BlockHash),
                    ],
                    ct).ConfigureAwait(false);
            }
        });
    }

    public IReadOnlyList<GxPAuditChainEntry> GetChain(ClinicalTenantId tenantId, string? entityName = null) =>
        Task.Run(() => _inner.GetChainAsync(tenantId, entityName, CancellationToken.None)).GetAwaiter().GetResult();

    public GxPAuditVerificationResult VerifyChain(ClinicalTenantId tenantId, string? entityName = null) =>
        Task.Run(() => _inner.VerifyChainAsync(tenantId, entityName, CancellationToken.None)).GetAwaiter().GetResult();
}
