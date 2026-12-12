using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

namespace Cadence.Database.Signatures;

/// <summary>
/// Configuration options for <see cref="PostgresSigTokenUseStore{TContext}"/> retention and background pruning
/// (<c>PLAT-FEAT-703</c> Req 8).
/// </summary>
public sealed class SigTokenRetentionOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Cadence:SignatureTokens";

    /// <summary>Environment variable configuring the minimum audit-retention floor in days for consumed signature tokens.</summary>
    public const string AuditRetentionFloorDaysEnvironmentVariable = "CADENCE_SIG_TOKEN_AUDIT_RETENTION_FLOOR_DAYS";

    /// <summary>
    /// Minimum retention floor for consumed signature token rows (<c>Audit retention &gt;= subject record retention</c>).
    /// When set, rows consumed more recently than <c>now - AuditRetentionFloor</c> are never pruned even after their
    /// short replay window (<c>RetainUntil</c>) expires.
    /// </summary>
    public TimeSpan? AuditRetentionFloor { get; set; }

    /// <summary>Interval between background prune passes (defaults to 1 hour).</summary>
    public TimeSpan PruneInterval { get; set; } = TimeSpan.FromHours(1);
}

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
public sealed class PostgresSigTokenUseStore<TContext>(
    IServiceScopeFactory scopes,
    IClock clock,
    IHttpContextAccessor? httpContextAccessor = null,
    ILegalHoldGuard? legalHoldGuard = null,
    IOptions<SigTokenRetentionOptions>? retentionOptions = null,
    ITenantDirectory? tenantDirectory = null) : IDurableSigTokenUseStore
    where TContext : DbContext
{
    private volatile string? _cachedQuotedTableName;

    /// <summary>Effective audit-retention floor bound from <see cref="SigTokenRetentionOptions"/>.</summary>
    public TimeSpan? AuditRetentionFloor => retentionOptions?.Value.AuditRetentionFloor;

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
    /// active tenant (failing closed if tenant scope cannot be confirmed or any tenant holds the record class).
    /// </summary>
    /// <returns>Number of pruned rows, or <c>0</c> when blocked by legal holds or retention floor.</returns>
    public async Task<int> PruneExpiredTokensAsync(
        CancellationToken cancellationToken,
        IReadOnlyCollection<TenantId>? tenantsToVerify = null)
    {
        if (!await CanPruneAcrossAllTenantsAsync(tenantsToVerify, cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var tokens = db.Set<ConsumedSignatureToken>();
        DateTimeOffset now = clock.UtcNow;
        DateTimeOffset? consumedCutoff = AuditRetentionFloor is { } floor && floor > TimeSpan.Zero
            ? now - floor
            : null;

        if (!db.Database.IsRelational())
        {
            return 0;
        }

        IQueryable<ConsumedSignatureToken> expiredQuery = tokens.Where(t => t.RetainUntil < now);
        if (consumedCutoff is { } cutoff)
        {
            expiredQuery = expiredQuery.Where(t => t.ConsumedAt <= cutoff);
        }

        return await expiredQuery.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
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
            return true;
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
}

/// <summary>
/// Periodic background pruner for <see cref="PostgresSigTokenUseStore{TContext}"/>, keeping cross-tenant legal-hold
/// evaluation and retention-floor pruning off the hot electronic-signature consumption path.
/// </summary>
internal sealed partial class SigTokenPruneBackgroundService<TContext>(
    ISigTokenUseStore store,
    IOptions<SigTokenRetentionOptions> options,
    ILogger<SigTokenPruneBackgroundService<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (store is not PostgresSigTokenUseStore<TContext> durableStore)
        {
            return;
        }

        TimeSpan interval = options.Value.PruneInterval > TimeSpan.Zero
            ? options.Value.PruneInterval
            : TimeSpan.FromHours(1);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
                await durableStore.PruneExpiredTokensAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogPruneFailed(logger, typeof(TContext).Name, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Background prune of consumed signature tokens for {ContextName} failed; will retry on next interval.")]
    private static partial void LogPruneFailed(ILogger logger, string contextName, Exception exception);
}

/// <summary>Registration of the durable e-signature single-use store.</summary>
public static class SigTokenUseStoreServiceCollectionExtensions
{
    /// <summary>
    /// Replaces the process-local <see cref="ReplayCache"/> that <c>AddCadenceSecurity</c> registers with
    /// <see cref="PostgresSigTokenUseStore{TContext}"/>, binds <see cref="SigTokenRetentionOptions"/> from
    /// configuration, and registers background hold-checked pruning so a signature token is single use across every
    /// instance and restart of this host (ADR-2515, #5434, <c>PLAT-FEAT-703</c> Req 8).
    /// </summary>
    public static IServiceCollection AddCadenceDurableSigTokenStore<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IClock>(SystemClock.Instance);
        services.AddOptions<SigTokenRetentionOptions>()
            .Configure<IServiceProvider>((opts, sp) =>
            {
                IConfiguration? cfg = sp.GetService<IConfiguration>();
                if (cfg is null)
                {
                    return;
                }

                cfg.GetSection(SigTokenRetentionOptions.SectionName).Bind(opts);
                string? floorDaysRaw = cfg[SigTokenRetentionOptions.AuditRetentionFloorDaysEnvironmentVariable];
                if (opts.AuditRetentionFloor is null
                    && !string.IsNullOrWhiteSpace(floorDaysRaw)
                    && double.TryParse(floorDaysRaw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double floorDays)
                    && floorDays > 0)
                {
                    opts.AuditRetentionFloor = TimeSpan.FromDays(floorDays);
                }
            });
        services.RemoveAll<ISigTokenUseStore>();
        services.AddSingleton<ISigTokenUseStore, PostgresSigTokenUseStore<TContext>>();
        services.AddHostedService<SigTokenPruneBackgroundService<TContext>>();
        return services;
    }
}
