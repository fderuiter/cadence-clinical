using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Security;
using Cadence.Kernel.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Cadence.Core.GxP.Signatures;

/// <summary>
/// Core-owned <see cref="ISigTokenRetentionGuard"/> backed by <c>core.electronic_signature_receipts</c>
/// (<c>CORE-NFR-710</c>). Iterates active tenants from <see cref="ITenantDirectory"/>, binds <c>cadence.tenant_id</c>
/// per tenant inside a read transaction so Forced RLS never silently hides rows during background pruning, and
/// executes single-schema queries in <c>core</c> (zero cross-schema SQL joins) to protect any consumed signature
/// token ID still referenced by a persisted electronic signature receipt.
/// </summary>
/// <param name="scopes">Service scope factory used to resolve <see cref="CoreSignatureTokenDbContext"/> and <see cref="ITenantDirectory"/>.</param>
public sealed class CoreSignatureReceiptRetentionGuard(IServiceScopeFactory scopes) : ISigTokenRetentionGuard
{
    private readonly IServiceScopeFactory _scopes = scopes ?? throw new ArgumentNullException(nameof(scopes));

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> GetProtectedTokenIdsAsync(
        IReadOnlyCollection<string> candidateTokenIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidateTokenIds);
        if (candidateTokenIds.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        string[] distinctCandidates = candidateTokenIds
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (distinctCandidates.Length == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        CoreSignatureTokenDbContext? db = scope.ServiceProvider.GetService<CoreSignatureTokenDbContext>();
        ITenantDirectory? tenantDirectory = scope.ServiceProvider.GetService<ITenantDirectory>();
        if (db is null || tenantDirectory is null)
        {
            // Fail closed if the Core receipt context or tenant directory is unavailable in this host.
            return new HashSet<string>(distinctCandidates, StringComparer.Ordinal);
        }

        IReadOnlyList<TenantId> activeTenants;
        try
        {
            activeTenants = await tenantDirectory.ListActiveAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Fail closed: protect every candidate token if active tenants cannot be enumerated.
            return new HashSet<string>(distinctCandidates, StringComparer.Ordinal);
        }

        if (activeTenants is null || activeTenants.Count == 0 || activeTenants.Any(static t => t.IsEmpty))
        {
            // Fail closed: never allow pruning without at least one valid active tenant scope.
            return new HashSet<string>(distinctCandidates, StringComparer.Ordinal);
        }

        bool isNpgsql = db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) is true;
        var protectedTokens = new HashSet<string>(StringComparer.Ordinal);

        if (isNpgsql)
        {
            foreach (TenantId tenant in activeTenants)
            {
                List<string> tenantReferenced = await QueryReferencedTokensForTenantPostgresAsync(
                    db, tenant, distinctCandidates, cancellationToken).ConfigureAwait(false);
                protectedTokens.UnionWith(tenantReferenced);
            }

            return protectedTokens;
        }

        foreach (TenantId tenant in activeTenants)
        {
            var clinicalTenant = new ClinicalTenantId(tenant.Value);
            List<string> tenantReferenced = await db.ElectronicSignatureReceipts
                .AsNoTracking()
                .Where(r => r.TenantId == clinicalTenant
                    && r.SignatureTokenId != null
                    && distinctCandidates.Contains(r.SignatureTokenId))
                .Select(r => r.SignatureTokenId!)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            protectedTokens.UnionWith(tenantReferenced);
        }

        return protectedTokens;
    }

    private static async Task<List<string>> QueryReferencedTokensForTenantPostgresAsync(
        CoreSignatureTokenDbContext db,
        TenantId tenant,
        string[] candidateTokenIds,
        CancellationToken cancellationToken)
    {
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(
            async ct =>
            {
                await using IDbContextTransaction efTx = await db.Database
                    .BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
                    .ConfigureAwait(false);
                DbConnection conn = db.Database.GetDbConnection();
                DbTransaction tx = efTx.GetDbTransaction();

                await SetLocalTenantAsync(conn, tx, tenant.Value.ToString("D"), ct).ConfigureAwait(false);
                try
                {
                    var referenced = new List<string>();
                    await using DbCommand cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        SELECT DISTINCT "SignatureTokenId"
                        FROM "core"."electronic_signature_receipts"
                        WHERE "SignatureTokenId" IS NOT NULL
                          AND "SignatureTokenId" = ANY(@tokens)
                        """;
                    cmd.Parameters.Add(new NpgsqlParameter("tokens", candidateTokenIds));

                    await using DbDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        referenced.Add(reader.GetString(0));
                    }

                    return referenced;
                }
                finally
                {
                    await SetLocalTenantAsync(conn, tx, string.Empty, ct).ConfigureAwait(false);
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task SetLocalTenantAsync(
        DbConnection connection,
        DbTransaction transaction,
        string tenantValue,
        CancellationToken cancellationToken)
    {
        await using DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = $"SELECT pg_catalog.set_config('{StandaloneTenantIsolationSql.TenantSetting}', @tenant, true)";
        DbParameter param = cmd.CreateParameter();
        param.ParameterName = "tenant";
        param.Value = tenantValue;
        cmd.Parameters.Add(param);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
