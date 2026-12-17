using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Security;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Signatures;

/// <summary>
/// Durable PostgreSQL row stored in <c>core.electronic_signature_receipts</c> linking each 21 CFR Part 11
/// keyed HMAC-SHA256 signature receipt to its consumed <c>X-Sig-Token</c> <c>jti</c> and signing key <c>kid</c>.
/// </summary>
public sealed class ElectronicSignatureReceiptRecord
{
    /// <summary>Unique UUIDv7 signature identifier.</summary>
    public Guid SignatureId { get; init; }

    /// <summary>Strongly-typed tenant scope identifier.</summary>
    public ClinicalTenantId TenantId { get; init; }

    /// <summary>Verified signer identifier.</summary>
    public string SignerId { get; init; } = string.Empty;

    /// <summary>Verified printed name of the signer.</summary>
    public string SignerDisplayName { get; init; } = string.Empty;

    /// <summary>Explicit 21 CFR Part 11 meaning of the signature.</summary>
    public string Intent { get; init; } = string.Empty;

    /// <summary>Logical entity type signed.</summary>
    public string TargetEntity { get; init; } = string.Empty;

    /// <summary>Logical entity key signed.</summary>
    public string TargetEntityKey { get; init; } = string.Empty;

    /// <summary>Exact signed revision number.</summary>
    public int TargetRevision { get; init; }

    /// <summary>Cryptographic digest of the signed record content.</summary>
    public string RecordDigest { get; init; } = string.Empty;

    /// <summary>Mandatory reason for signing.</summary>
    public string ReasonForChange { get; init; } = string.Empty;

    /// <summary>Consumed single-use <c>X-Sig-Token</c> <c>jti</c> claim, when bound to a step-up token.</summary>
    public string? SignatureTokenId { get; init; }

    /// <summary>Versioned HMAC signing key identifier (<c>kid</c>).</summary>
    public string KeyId { get; init; } = ConfiguredGxPSignatureKeyProvider.DefaultKeyId;

    /// <summary>Keyed HMAC-SHA256 hex digest binding all canonical receipt fields.</summary>
    public string SignatureHash { get; init; } = string.Empty;

    /// <summary>UTC timestamp when signed (from injected <c>IGxPClock</c>).</summary>
    public DateTimeOffset SignedAtUtc { get; init; }
}

/// <summary>EF Core mapping for <see cref="ElectronicSignatureReceiptRecord"/> in <c>core.electronic_signature_receipts</c>.</summary>
public sealed class ElectronicSignatureReceiptConfiguration : IEntityTypeConfiguration<ElectronicSignatureReceiptRecord>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ElectronicSignatureReceiptRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("electronic_signature_receipts");
        builder.HasKey(r => r.SignatureId);
        builder.Property(r => r.TenantId)
            .HasConversion<ClinicalTenantIdConverter>()
            .HasColumnName(StandaloneTenantModelExtensions.TenantColumnName)
            .IsRequired();
        builder.Property(r => r.SignerId).HasMaxLength(256).IsRequired();
        builder.Property(r => r.SignerDisplayName).HasMaxLength(256).IsRequired();
        builder.Property(r => r.Intent).HasMaxLength(128).IsRequired();
        builder.Property(r => r.TargetEntity).HasMaxLength(128).IsRequired();
        builder.Property(r => r.TargetEntityKey).HasMaxLength(256).IsRequired();
        builder.Property(r => r.TargetRevision).IsRequired();
        builder.Property(r => r.RecordDigest).HasMaxLength(256).IsRequired();
        builder.Property(r => r.ReasonForChange).HasMaxLength(2000).IsRequired();
        builder.Property(r => r.SignatureTokenId).HasMaxLength(128);
        builder.Property(r => r.KeyId).HasMaxLength(64).IsRequired();
        builder.Property(r => r.SignatureHash).HasMaxLength(128).IsRequired();
        builder.Property(r => r.SignedAtUtc).IsRequired();

        builder.HasIndex(r => r.TenantId);
        builder.HasIndex(r => r.SignatureTokenId);
        builder.HasIndex(r => new { r.TargetEntity, r.TargetEntityKey });
    }
}

/// <summary>
/// Bounded filter criteria for querying tenant-scoped 21 CFR Part 11 signature receipts from
/// <c>core.electronic_signature_receipts</c> without cross-schema SQL joins.
/// </summary>
/// <param name="TargetEntity">Optional exact logical entity type filter.</param>
/// <param name="TargetEntityKey">Optional exact logical entity key filter.</param>
/// <param name="SignerId">Optional exact verified signer identifier filter.</param>
/// <param name="FromUtc">Optional inclusive UTC lower bound on <see cref="GxPSignatureReceipt.SignedAtUtc"/>.</param>
/// <param name="ToUtc">Optional inclusive UTC upper bound on <see cref="GxPSignatureReceipt.SignedAtUtc"/>.</param>
/// <param name="Limit">Maximum number of receipts to return (clamped to <c>[1, MaxLimit]</c>).</param>
public sealed record GxPSignatureReceiptQuery(
    string? TargetEntity = null,
    string? TargetEntityKey = null,
    string? SignerId = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int Limit = GxPSignatureReceiptQuery.DefaultLimit)
{
    /// <summary>Default bounded page size for signature receipt queries.</summary>
    public const int DefaultLimit = 50;

    /// <summary>Maximum allowed page size for signature receipt queries.</summary>
    public const int MaxLimit = 200;

    /// <summary>Returns <see cref="Limit"/> clamped to <c>[1, MaxLimit]</c>.</summary>
    public int EffectiveLimit => Math.Clamp(Limit, 1, MaxLimit);
}

/// <summary>
/// Persists and retrieves 21 CFR Part 11 <see cref="GxPSignatureReceipt"/> records. When invoked inside an active
/// <c>GxPProductWriteTransaction</c>, writes enlist into the same relational transaction so receipts roll back
/// atomically if the mutation fails.
/// </summary>
public interface IGxPSignatureReceiptStore
{
    /// <summary>
    /// Enlists persistence of <paramref name="receipt"/> into the active relational write transaction when one
    /// is open, or persists it immediately when called standalone.
    /// </summary>
    void StageOrPersist(GxPSignatureReceipt receipt);

    /// <summary>Loads a persisted receipt by <paramref name="signatureId"/>, or <see langword="null"/> if not found.</summary>
    Task<GxPSignatureReceipt?> GetAsync(Guid signatureId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists tenant-scoped persisted signature receipts matching <paramref name="query"/>, ordered newest-first
    /// and bounded to at most <see cref="GxPSignatureReceiptQuery.MaxLimit"/> rows.
    /// </summary>
    Task<IReadOnlyList<GxPSignatureReceipt>> ListAsync(
        ClinicalTenantId tenantId,
        GxPSignatureReceiptQuery query,
        CancellationToken cancellationToken = default);
}

/// <summary>Process-local fallback <see cref="IGxPSignatureReceiptStore"/> used when PostgreSQL Core storage is not wired.</summary>
public sealed class InMemoryGxPSignatureReceiptStore : IGxPSignatureReceiptStore
{
    private readonly ConcurrentDictionary<Guid, GxPSignatureReceipt> _receipts = new();

    /// <inheritdoc />
    public void StageOrPersist(GxPSignatureReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (TransactionWriteEnlistmentAmbient.Current is { } scope)
        {
            scope.EnlistBeforeCommit(
                static (_, _, _) => Task.CompletedTask,
                onCommitted: () => _receipts[receipt.SignatureId] = receipt);
            return;
        }

        _receipts[receipt.SignatureId] = receipt;
    }

    /// <inheritdoc />
    public Task<GxPSignatureReceipt?> GetAsync(Guid signatureId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_receipts.TryGetValue(signatureId, out GxPSignatureReceipt? found) ? found : null);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<GxPSignatureReceipt>> ListAsync(
        ClinicalTenantId tenantId,
        GxPSignatureReceiptQuery query,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(query);
        if (tenantId.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<GxPSignatureReceipt>>([]);
        }

        IReadOnlyList<GxPSignatureReceipt> results = FilterInMemory(_receipts.Values, tenantId, query);
        return Task.FromResult(results);
    }

    internal static IReadOnlyList<GxPSignatureReceipt> FilterInMemory(
        IEnumerable<GxPSignatureReceipt> source,
        ClinicalTenantId tenantId,
        GxPSignatureReceiptQuery query)
    {
        string? targetEntity = NormalizeFilter(query.TargetEntity);
        string? targetEntityKey = NormalizeFilter(query.TargetEntityKey);
        string? signerId = NormalizeFilter(query.SignerId);

        IEnumerable<GxPSignatureReceipt> filtered = source.Where(r => r.TenantId == tenantId);
        if (targetEntity is not null)
        {
            filtered = filtered.Where(r => string.Equals(r.TargetEntity, targetEntity, StringComparison.Ordinal));
        }

        if (targetEntityKey is not null)
        {
            filtered = filtered.Where(r => string.Equals(r.TargetEntityKey, targetEntityKey, StringComparison.Ordinal));
        }

        if (signerId is not null)
        {
            filtered = filtered.Where(r => string.Equals(r.SignerId, signerId, StringComparison.Ordinal));
        }

        if (query.FromUtc is { } fromUtc)
        {
            filtered = filtered.Where(r => r.SignedAtUtc >= fromUtc);
        }

        if (query.ToUtc is { } toUtc)
        {
            filtered = filtered.Where(r => r.SignedAtUtc <= toUtc);
        }

        return [.. filtered
            .OrderByDescending(r => r.SignedAtUtc)
            .ThenByDescending(r => r.SignatureId)
            .Take(query.EffectiveLimit)];
    }

    private static string? NormalizeFilter(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Durable PostgreSQL <see cref="IGxPSignatureReceiptStore"/> writing to <c>core.electronic_signature_receipts</c>.
/// Enlists parameterized SQL into the active <c>GxPProductWriteTransaction</c> when one is open, and falls back
/// to a direct connection on <see cref="CoreSignatureTokenDbContext"/> when called standalone.
/// </summary>
public sealed class PostgresGxPSignatureReceiptStore(IServiceScopeFactory scopes) : IGxPSignatureReceiptStore
{
    private const string InsertSql = """
        INSERT INTO "core"."electronic_signature_receipts" (
            "SignatureId",
            "tenant_id",
            "SignerId",
            "SignerDisplayName",
            "Intent",
            "TargetEntity",
            "TargetEntityKey",
            "TargetRevision",
            "RecordDigest",
            "ReasonForChange",
            "SignatureTokenId",
            "KeyId",
            "SignatureHash",
            "SignedAtUtc")
        VALUES (
            @signatureId,
            @tenantId,
            @signerId,
            @signerDisplayName,
            @intent,
            @targetEntity,
            @targetEntityKey,
            @targetRevision,
            @recordDigest,
            @reasonForChange,
            @signatureTokenId,
            @keyId,
            @signatureHash,
            @signedAtUtc);
        """;

    private readonly ConcurrentDictionary<Guid, GxPSignatureReceipt> _inMemoryFallback = new();

    /// <inheritdoc />
    public void StageOrPersist(GxPSignatureReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);

        if (TransactionWriteEnlistmentAmbient.Current is { } scope)
        {
            scope.EnlistBeforeCommit(
                (connection, transaction, ct) => InsertAsync(connection, transaction, receipt, ct));
            return;
        }

        PersistStandalone(receipt);
    }

    /// <inheritdoc />
    public async Task<GxPSignatureReceipt?> GetAsync(Guid signatureId, CancellationToken cancellationToken = default)
    {
        if (signatureId == Guid.Empty)
        {
            return null;
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        CoreSignatureTokenDbContext? db = scope.ServiceProvider.GetService<CoreSignatureTokenDbContext>();
        if (db is null || !db.Database.IsRelational())
        {
            return _inMemoryFallback.TryGetValue(signatureId, out GxPSignatureReceipt? cached) ? cached : null;
        }

        ElectronicSignatureReceiptRecord? row = await db.ElectronicSignatureReceipts
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.SignatureId == signatureId, cancellationToken)
            .ConfigureAwait(false);

        return row is null ? null : MapToReceipt(row);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GxPSignatureReceipt>> ListAsync(
        ClinicalTenantId tenantId,
        GxPSignatureReceiptQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (tenantId.IsEmpty)
        {
            return [];
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        CoreSignatureTokenDbContext? db = scope.ServiceProvider.GetService<CoreSignatureTokenDbContext>();
        if (db is null || !db.Database.IsRelational())
        {
            return InMemoryGxPSignatureReceiptStore.FilterInMemory(_inMemoryFallback.Values, tenantId, query);
        }

        IQueryable<ElectronicSignatureReceiptRecord> rows = db.ElectronicSignatureReceipts
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId);

        if (!string.IsNullOrWhiteSpace(query.TargetEntity))
        {
            string targetEntity = query.TargetEntity.Trim();
            rows = rows.Where(r => r.TargetEntity == targetEntity);
        }

        if (!string.IsNullOrWhiteSpace(query.TargetEntityKey))
        {
            string targetEntityKey = query.TargetEntityKey.Trim();
            rows = rows.Where(r => r.TargetEntityKey == targetEntityKey);
        }

        if (!string.IsNullOrWhiteSpace(query.SignerId))
        {
            string signerId = query.SignerId.Trim();
            rows = rows.Where(r => r.SignerId == signerId);
        }

        if (query.FromUtc is { } fromUtc)
        {
            rows = rows.Where(r => r.SignedAtUtc >= fromUtc);
        }

        if (query.ToUtc is { } toUtc)
        {
            rows = rows.Where(r => r.SignedAtUtc <= toUtc);
        }

        List<ElectronicSignatureReceiptRecord> matches = await rows
            .OrderByDescending(r => r.SignedAtUtc)
            .ThenByDescending(r => r.SignatureId)
            .Take(query.EffectiveLimit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. matches.Select(MapToReceipt)];
    }

    private void PersistStandalone(GxPSignatureReceipt receipt)
    {
        using IServiceScope scope = scopes.CreateScope();
        CoreSignatureTokenDbContext? db = scope.ServiceProvider.GetService<CoreSignatureTokenDbContext>();
        if (db is null || !db.Database.IsRelational())
        {
            _inMemoryFallback[receipt.SignatureId] = receipt;
            return;
        }

        DbConnection connection = db.Database.GetDbConnection();
        bool shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            db.Database.OpenConnection();
        }

        try
        {
            using DbCommand cmd = CreateInsertCommand(connection, transaction: null, receipt);
            cmd.ExecuteNonQuery();
        }
        finally
        {
            if (shouldClose)
            {
                db.Database.CloseConnection();
            }
        }
    }

    private static async Task InsertAsync(
        DbConnection connection,
        DbTransaction transaction,
        GxPSignatureReceipt receipt,
        CancellationToken cancellationToken)
    {
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        await using DbCommand cmd = CreateInsertCommand(connection, transaction, receipt);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static DbCommand CreateInsertCommand(
        DbConnection connection,
        DbTransaction? transaction,
        GxPSignatureReceipt receipt)
    {
        DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = InsertSql;

        AddParam(cmd, "@signatureId", receipt.SignatureId);
        AddParam(cmd, "@tenantId", receipt.TenantId.Value);
        AddParam(cmd, "@signerId", receipt.SignerId);
        AddParam(cmd, "@signerDisplayName", receipt.SignerDisplayName);
        AddParam(cmd, "@intent", receipt.Intent);
        AddParam(cmd, "@targetEntity", receipt.TargetEntity);
        AddParam(cmd, "@targetEntityKey", receipt.TargetEntityKey);
        AddParam(cmd, "@targetRevision", receipt.TargetRevision);
        AddParam(cmd, "@recordDigest", receipt.RecordDigest);
        AddParam(cmd, "@reasonForChange", receipt.ReasonForChange);
        AddParam(cmd, "@signatureTokenId", (object?)receipt.SignatureTokenId ?? DBNull.Value);
        AddParam(cmd, "@keyId", receipt.KeyId);
        AddParam(cmd, "@signatureHash", receipt.SignatureHash);
        AddParam(cmd, "@signedAtUtc", receipt.SignedAtUtc);

        return cmd;
    }

    private static void AddParam(DbCommand cmd, string name, object value)
    {
        DbParameter param = cmd.CreateParameter();
        param.ParameterName = name;
        param.Value = value;
        cmd.Parameters.Add(param);
    }

    private static GxPSignatureReceipt MapToReceipt(ElectronicSignatureReceiptRecord row) =>
        new(
            row.SignatureId,
            row.TenantId,
            row.SignerId,
            row.Intent,
            row.TargetEntity,
            row.TargetEntityKey,
            row.TargetRevision,
            row.RecordDigest,
            row.SignatureHash,
            row.SignedAtUtc,
            row.SignerDisplayName,
            row.ReasonForChange,
            row.SignatureTokenId,
            row.KeyId);
}
