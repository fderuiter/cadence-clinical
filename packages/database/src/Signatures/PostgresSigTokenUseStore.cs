using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Security;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

namespace Cadence.Database.Signatures;

/// <summary>
/// The durable <see cref="ISigTokenUseStore"/>: each use is an insert into <typeparamref name="TContext"/>'s
/// <c>consumed_signature_tokens</c>, whose primary key on the token id lets exactly one insert succeed however many
/// instances race, and which survives a restart (ADR-2515). Supports atomic transaction-enlisted consumption
/// (<see cref="TryRecordFirstUseInTransactionAsync"/>) over an active relational <see cref="DbConnection"/> and
/// <see cref="DbTransaction"/> so failed or rolled-back writes never burn the signer's step-up token.
/// The context must map <see cref="ConsumedSignatureToken"/> with <see cref="ConsumedSignatureTokenConfiguration"/>.
/// @req:SRS-SYS-005
/// </summary>
/// <typeparam name="TContext">The host's own context, whose schema holds the table.</typeparam>
public sealed partial class PostgresSigTokenUseStore<TContext>(
    IServiceScopeFactory scopes,
    IClock clock,
    IHttpContextAccessor? httpContextAccessor = null,
    ILegalHoldGuard? legalHoldGuard = null,
    IOptions<SigTokenRetentionOptions>? retentionOptions = null,
    ITenantDirectory? tenantDirectory = null,
    ILogger<PostgresSigTokenUseStore<TContext>>? logger = null,
    ISigTokenRetentionGuard? retentionGuard = null) : IDurableSigTokenUseStore, ISigTokenPruneStatus
    where TContext : DbContext
{
    private volatile string? _cachedQuotedTableName;
    private int _loggedMissingLegalHoldGuard;

    /// <summary>Effective audit-retention floor bound from <see cref="SigTokenRetentionOptions"/>.</summary>
    public TimeSpan? AuditRetentionFloor => retentionOptions?.Value.AuditRetentionFloor;

    /// <summary>Effective lower bound for <see cref="AuditRetentionFloor"/>.</summary>
    public TimeSpan MinimumAuditRetentionFloor =>
        retentionOptions?.Value.MinimumAuditRetentionFloor is { } min && min > TimeSpan.Zero
            ? min
            : SigTokenRetentionOptions.DefaultMinimumAuditRetentionFloor;

    /// <inheritdoc />
    public bool HasLegalHoldGuard => legalHoldGuard is not null;

    /// <inheritdoc />
    public bool HasTenantDirectory => tenantDirectory is not null;

    /// <inheritdoc />
    public bool HasRetentionGuard => retentionGuard is not null && retentionGuard is not FailClosedSigTokenRetentionGuard;

    /// <inheritdoc />
    public bool HasAuditRetentionFloor =>
        AuditRetentionFloor is { } floor && floor >= MinimumAuditRetentionFloor;

    /// <inheritdoc />
    public bool IsBackgroundPruningEnabled =>
        HasLegalHoldGuard && HasTenantDirectory && HasRetentionGuard && HasAuditRetentionFloor;

    /// <inheritdoc />
    public async Task<bool> IsConsumedAsync(string tokenId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(tokenId) || tokenId.Length > ConsumedSignatureTokenConfiguration.MaxTokenIdLength)
        {
            return false;
        }

        TContext? requestContext = TryResolveCleanRequestDbContext();
        AsyncServiceScope? scope = requestContext is null ? scopes.CreateAsyncScope() : null;
        try
        {
            var db = requestContext ?? scope!.Value.ServiceProvider.GetRequiredService<TContext>();
            DateTimeOffset now = clock.UtcNow;
            ConsumedSignatureToken? existing = await db.Set<ConsumedSignatureToken>()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.TokenId == tokenId, cancellationToken)
                .ConfigureAwait(false);
            return existing is not null && existing.RetainUntil > now;
        }
        finally
        {
            if (scope is { } ownedScope)
            {
                await ownedScope.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public Task<bool> TryRecordFirstUseAsync(string tokenId, DateTimeOffset retainUntil, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenId);
        return TryRecordFirstUseAsync([(tokenId, retainUntil)], cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> TryRecordFirstUseBatchAsync(
        IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uses);
        return TryRecordFirstUseAsync(uses, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> TryRecordFirstUseInTransactionAsync(
        DbConnection connection,
        DbTransaction transaction,
        string tokenId,
        DateTimeOffset retainUntil,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (string.IsNullOrWhiteSpace(tokenId) || tokenId.Length > ConsumedSignatureTokenConfiguration.MaxTokenIdLength)
        {
            return false;
        }

        string quotedTable = await ResolveQuotedTableNameAsync().ConfigureAwait(false);
        DateTimeOffset now = clock.UtcNow;

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        await using DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;

        bool isNpgsql = connection is NpgsqlConnection;
        if (isNpgsql)
        {
            // ON CONFLICT DO NOTHING acquires PostgreSQL's speculative unique-index lock without aborting the
            // enclosing transaction block: concurrent replays serialize cleanly and the loser rolls back with 401.
            cmd.CommandText = $"""
                INSERT INTO {quotedTable} ("TokenId", "ConsumedAt", "RetainUntil")
                VALUES (@tokenId, @consumedAt, @retainUntil)
                ON CONFLICT ("TokenId") DO NOTHING
                RETURNING "TokenId";
                """;
        }
        else
        {
            cmd.CommandText = $"""
                INSERT OR IGNORE INTO {quotedTable} ("TokenId", "ConsumedAt", "RetainUntil")
                VALUES (@tokenId, @consumedAt, @retainUntil);
                """;
        }

        AddParameter(cmd, "@tokenId", tokenId);
        AddParameter(cmd, "@consumedAt", now);
        AddParameter(cmd, "@retainUntil", retainUntil);

        if (isNpgsql)
        {
            object? inserted = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return inserted is string;
        }

        int affected = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected == 1;
    }

    private async Task<string> ResolveQuotedTableNameAsync()
    {
        if (_cachedQuotedTableName is { } cached)
        {
            return cached;
        }

        AsyncServiceScope? ownedScope = null;
        TContext? ctx = httpContextAccessor?.HttpContext?.RequestServices.GetService<TContext>();
        if (ctx is null)
        {
            ownedScope = scopes.CreateAsyncScope();
            ctx = ownedScope.Value.ServiceProvider.GetRequiredService<TContext>();
        }

        try
        {
            IEntityType? entityType = ctx.Model.FindEntityType(typeof(ConsumedSignatureToken));
            string tableName = entityType?.GetTableName() ?? "consumed_signature_tokens";
            string? schema = entityType?.GetSchema() ?? ctx.Model.GetDefaultSchema();
            string resolved = string.IsNullOrWhiteSpace(schema)
                ? $"\"{tableName}\""
                : $"\"{schema}\".\"{tableName}\"";
            _cachedQuotedTableName = resolved;
            return resolved;
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        DbParameter param = command.CreateParameter();
        param.ParameterName = name;
        param.Value = value;
        command.Parameters.Add(param);
    }

    private async Task<bool> TryRecordFirstUseAsync(
        IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
        CancellationToken cancellationToken)
    {
        if (uses.Count == 0)
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (tokenId, _) in uses)
        {
            if (string.IsNullOrWhiteSpace(tokenId)
                || tokenId.Length > ConsumedSignatureTokenConfiguration.MaxTokenIdLength
                || !seen.Add(tokenId))
            {
                return false;
            }
        }

        AsyncServiceScope? ownedScope = null;
        TContext? requestDb = TryResolveCleanRequestDbContext();
        bool detachAfterSave = requestDb is not null;
        if (requestDb is null)
        {
            ownedScope = scopes.CreateAsyncScope();
            requestDb = ownedScope.Value.ServiceProvider.GetRequiredService<TContext>();
        }

        try
        {
            var tokens = requestDb.Set<ConsumedSignatureToken>();
            var now = clock.UtcNow;

            bool isNpgsql = requestDb.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) is true;
            if (!isNpgsql)
            {
                var allTokens = await tokens.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
                if (allTokens.Any(t => t.RetainUntil >= now && seen.Contains(t.TokenId)))
                {
                    return false;
                }
            }

            var added = new List<ConsumedSignatureToken>(uses.Count);
            foreach (var (tokenId, retainUntil) in uses)
            {
                var entity = new ConsumedSignatureToken { TokenId = tokenId, ConsumedAt = now, RetainUntil = retainUntil };
                tokens.Add(entity);
                added.Add(entity);
            }

            try
            {
                await requestDb.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (DbUpdateException ex) when (
                ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
                || string.Equals(ex.InnerException?.GetType().Name, "SqliteException", StringComparison.Ordinal))
            {
                return false;
            }
            catch (ArgumentException) when (!requestDb.Database.IsRelational())
            {
                return false;
            }
            finally
            {
                if (detachAfterSave)
                {
                    DetachEntities(requestDb, added);
                }
            }
        }
        finally
        {
            if (ownedScope.HasValue)
            {
                await ownedScope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Prunes expired <see cref="ConsumedSignatureToken"/> rows past both their replay window (<c>RetainUntil</c>) and
    /// the configured <see cref="AuditRetentionFloor"/>. Because <c>consumed_signature_tokens</c> is shared across
    /// tenants, pruning is executed off the signing hot path and checks <see cref="ILegalHoldGuard"/> across every
    /// active tenant, enforces a non-null <see cref="AuditRetentionFloor"/> at or above
    /// <see cref="MinimumAuditRetentionFloor"/>, and consults <see cref="ISigTokenRetentionGuard"/> (defaulting to
    /// <see cref="FailClosedSigTokenRetentionGuard.Instance"/>) so tokens still referenced by retained electronic
    /// signature receipts are never physically deleted (<c>PLAT-FEAT-703</c> Req 8, <c>CORE-NFR-710</c>).
    /// </summary>
    /// <returns>Number of pruned rows, or <c>0</c> when blocked by legal holds, retention floor, or receipt guards.</returns>
    public async Task<int> PruneExpiredTokensAsync(
        CancellationToken cancellationToken,
        IReadOnlyCollection<TenantId>? tenantsToVerify = null)
    {
        if (!await CanPruneAcrossAllTenantsAsync(tenantsToVerify, cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        if (!HasAuditRetentionFloor)
        {
            return 0;
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var tokens = db.Set<ConsumedSignatureToken>();
        DateTimeOffset now = clock.UtcNow;
        DateTimeOffset consumedCutoff = now - AuditRetentionFloor!.Value;

        if (!db.Database.IsRelational())
        {
            return 0;
        }

        List<string> candidateTokenIds = await tokens
            .AsNoTracking()
            .Where(t => t.RetainUntil < now && t.ConsumedAt <= consumedCutoff)
            .Select(t => t.TokenId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (candidateTokenIds.Count == 0)
        {
            return 0;
        }

        ISigTokenRetentionGuard effectiveGuard = retentionGuard ?? FailClosedSigTokenRetentionGuard.Instance;
        IReadOnlySet<string> protectedTokenIds = await effectiveGuard
            .GetProtectedTokenIdsAsync(candidateTokenIds, cancellationToken)
            .ConfigureAwait(false);

        List<string> prunableTokenIds = candidateTokenIds
            .Where(id => !protectedTokenIds.Contains(id))
            .ToList();

        if (prunableTokenIds.Count == 0)
        {
            return 0;
        }

        return await tokens
            .Where(t => prunableTokenIds.Contains(t.TokenId))
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private TContext? TryResolveCleanRequestDbContext()
    {
        IServiceProvider? requestServices = httpContextAccessor?.HttpContext?.RequestServices;
        if (requestServices is null)
        {
            return null;
        }

        var candidate = requestServices.GetService<TContext>();
        if (candidate is null || candidate.ChangeTracker.HasChanges())
        {
            return null;
        }

        if (candidate.Database.IsRelational() && candidate.Database.CurrentTransaction is not null)
        {
            return null;
        }

        return candidate;
    }

    private async Task<bool> CanPruneAcrossAllTenantsAsync(
        IReadOnlyCollection<TenantId>? explicitTenants,
        CancellationToken cancellationToken)
    {
        if (legalHoldGuard is null)
        {
            if (logger is not null && Interlocked.Exchange(ref _loggedMissingLegalHoldGuard, 1) == 0)
            {
                LogPruneSkippedMissingLegalHoldGuard(logger, typeof(TContext).Name);
            }

            // Fail-closed (PLAT-FEAT-703 Req 8): never physically delete consumed_signature_tokens without an
            // ILegalHoldGuard that can confirm no active hold covers ConsumedSignatureToken.
            return false;
        }

        IReadOnlyCollection<TenantId> tenants;
        if (explicitTenants is not null)
        {
            tenants = explicitTenants;
        }
        else if (tenantDirectory is not null)
        {
            tenants = await tenantDirectory.ListActiveAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // Fail-closed: cannot confirm holds across all tenants sharing consumed_signature_tokens without a tenant directory.
            return false;
        }

        if (tenants.Count == 0)
        {
            // Fail-closed: require at least one confirmed tenant scope before executing a global table prune.
            return false;
        }

        foreach (TenantId tenant in tenants)
        {
            if (tenant.IsEmpty)
            {
                return false;
            }

            LegalHoldEvaluation evaluation = await legalHoldGuard.EvaluateAsync(
                new LegalHoldCheckRequest(
                    tenant,
                    LegalHoldScope.RecordClass,
                    nameof(ConsumedSignatureToken),
                    "PruneConsumedSignatureTokens",
                    RecordClass: nameof(ConsumedSignatureToken)),
                cancellationToken).ConfigureAwait(false);

            if (evaluation.IsBlocked || !evaluation.HoldStateConfirmed)
            {
                return false;
            }
        }

        return true;
    }

    private static void DetachEntities(TContext db, IEnumerable<ConsumedSignatureToken> entities)
    {
        foreach (var entity in entities)
        {
            db.Entry(entity).State = EntityState.Detached;
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Skipping prune of consumed signature tokens for {ContextName} (fail-closed): no ILegalHoldGuard is registered in this host.")]
    private static partial void LogPruneSkippedMissingLegalHoldGuard(ILogger logger, string contextName);
}
