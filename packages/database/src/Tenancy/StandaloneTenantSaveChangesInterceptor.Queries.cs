using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Cadence.Database.Tenancy;

public sealed partial class StandaloneTenantSaveChangesInterceptor
{
    private static readonly ConcurrentDictionary<IModel, string?> CtmsDistinctSitesSqlCache = new();

    private static readonly MethodInfo CountByTenantAsyncMethod =
        typeof(NonNpgsqlCapQueries).GetMethod(
            nameof(NonNpgsqlCapQueries.CountByTenantAsync),
            BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo CountByTenantSyncMethod =
        typeof(NonNpgsqlCapQueries).GetMethod(
            nameof(NonNpgsqlCapQueries.CountByTenantSync),
            BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo ReadSitesByTenantAsyncMethod =
        typeof(NonNpgsqlCapQueries).GetMethod(
            nameof(NonNpgsqlCapQueries.ReadSitesByTenantAsync),
            BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo ReadSitesByTenantSyncMethod =
        typeof(NonNpgsqlCapQueries).GetMethod(
            nameof(NonNpgsqlCapQueries.ReadSitesByTenantSync),
            BindingFlags.Public | BindingFlags.Static)!;

    private static string BuildTenantRowCountSql(IEntityType entityType)
    {
        string tableName = entityType.GetTableName()
            ?? throw new InvalidOperationException($"Entity '{entityType.Name}' has no mapped relational table.");
        string? schema = entityType.GetSchema();
        var storeObject = StoreObjectIdentifier.Table(tableName, schema);
        IProperty tenantProp = entityType.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName)
            ?? throw new InvalidOperationException($"Entity '{entityType.Name}' is missing TenantId metadata.");
        string tenantCol = tenantProp.GetColumnName(storeObject) ?? StandaloneTenantModelExtensions.TenantColumnName;
        string qualifiedTable = QualifyTable(schema, tableName);
        return $"SELECT COUNT(*)::int AS \"Value\" FROM {qualifiedTable} WHERE {QuotePgIdentifier(tenantCol)} = {{0}}";
    }

    private static string? BuildCtmsDistinctSitesUnionSql(IModel model)
    {
        var branches = new List<string>();
        foreach (IEntityType entityType in GetOperationalSiteEntityTypes(model))
        {
            string? tableName = entityType.GetTableName();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                continue;
            }

            string? schema = entityType.GetSchema();
            var storeObject = StoreObjectIdentifier.Table(tableName, schema);
            IProperty? tenantProp = entityType.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName);
            IProperty? siteProp = ResolveSiteProperty(entityType);
            if (tenantProp is null || siteProp is null)
            {
                continue;
            }

            string tenantCol = tenantProp.GetColumnName(storeObject) ?? StandaloneTenantModelExtensions.TenantColumnName;
            string? siteCol = siteProp.GetColumnName(storeObject);
            if (string.IsNullOrWhiteSpace(siteCol))
            {
                continue;
            }

            string qualifiedTable = QualifyTable(schema, tableName);
            string quotedTenantCol = QuotePgIdentifier(tenantCol);
            string quotedSiteCol = QuotePgIdentifier(siteCol);
            branches.Add(
                $"SELECT DISTINCT btrim({quotedSiteCol}) AS \"Value\" FROM {qualifiedTable} WHERE {quotedTenantCol} = {{0}} AND {quotedSiteCol} IS NOT NULL AND btrim({quotedSiteCol}) <> ''");
        }

        return branches.Count == 0 ? null : string.Join(" UNION ", branches);
    }

    private static async Task<List<string?>> QueryDistinctTenantSitesNonNpgsqlAsync(
        DbContext context,
        Guid targetTenantId,
        CancellationToken cancellationToken)
    {
        var results = new List<string?>();
        foreach (IEntityType entityType in GetOperationalSiteEntityTypes(context.Model))
        {
            IProperty? tenantProp = entityType.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName);
            IProperty? siteProp = ResolveSiteProperty(entityType);
            if (tenantProp is null || siteProp is null)
            {
                continue;
            }

            object tenantFilterValue = ResolveTenantClrFilterValue(tenantProp.ClrType, targetTenantId);
            var task = (Task<List<string?>>)ReadSitesByTenantAsyncMethod
                .MakeGenericMethod(entityType.ClrType, tenantProp.ClrType, siteProp.ClrType)
                .Invoke(null, [context, tenantFilterValue, siteProp.Name, cancellationToken])!;
            List<string?> rows = await task.ConfigureAwait(false);
            results.AddRange(rows);
        }

        return results;
    }

    private static List<string?> QueryDistinctTenantSitesNonNpgsqlSync(DbContext context, Guid targetTenantId)
    {
        var results = new List<string?>();
        foreach (IEntityType entityType in GetOperationalSiteEntityTypes(context.Model))
        {
            IProperty? tenantProp = entityType.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName);
            IProperty? siteProp = ResolveSiteProperty(entityType);
            if (tenantProp is null || siteProp is null)
            {
                continue;
            }

            object tenantFilterValue = ResolveTenantClrFilterValue(tenantProp.ClrType, targetTenantId);
            var rows = (List<string?>)ReadSitesByTenantSyncMethod
                .MakeGenericMethod(entityType.ClrType, tenantProp.ClrType, siteProp.ClrType)
                .Invoke(null, [context, tenantFilterValue, siteProp.Name])!;
            results.AddRange(rows);
        }

        return results;
    }

    private static object ResolveTenantClrFilterValue(Type tenantClrType, Guid targetTenantId)
    {
        if (tenantClrType == typeof(Guid))
        {
            return targetTenantId;
        }

        if (tenantClrType == typeof(TenantId))
        {
            return TenantId.FromGuid(targetTenantId);
        }

        if (tenantClrType == typeof(string))
        {
            return targetTenantId.ToString("D");
        }

        if (tenantClrType.GetConstructor([typeof(Guid)]) is { } guidCtor)
        {
            return guidCtor.Invoke([targetTenantId]);
        }

        throw new InvalidOperationException($"Unsupported TenantId CLR type '{tenantClrType.FullName}'.");
    }

    private static IEnumerable<IEntityType> GetOperationalSiteEntityTypes(IModel model)
    {
        foreach (IEntityType entityType in model.GetEntityTypes())
        {
            if (entityType.IsOwned()
                || entityType.BaseType is not null
                || entityType.HasSharedClrType
                || entityType.FindPrimaryKey() is null
                || StandaloneTenantModelExtensions.IsImmutableStandaloneHistoryEntity(entityType)
                || entityType.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName) is null)
            {
                continue;
            }

            if (ResolveSiteProperty(entityType) is not null)
            {
                yield return entityType;
            }
        }
    }

    private static IProperty? ResolveSiteProperty(IEntityType entityType)
    {
        if (entityType.FindProperty("SiteId") is { } siteIdProp
            && (siteIdProp.ClrType == typeof(string) || siteIdProp.ClrType == typeof(KernelSiteCode)))
        {
            return siteIdProp;
        }

        if (entityType.FindProperty("SiteCode") is { } siteCodeProp
            && (siteCodeProp.ClrType == typeof(string) || siteCodeProp.ClrType == typeof(KernelSiteCode)))
        {
            return siteCodeProp;
        }

        return null;
    }

    private static string QualifyTable(string? schema, string tableName) =>
        string.IsNullOrWhiteSpace(schema)
            ? QuotePgIdentifier(tableName)
            : $"{QuotePgIdentifier(schema)}.{QuotePgIdentifier(tableName)}";

    private static string QuotePgIdentifier(string identifier) =>
        $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static class NonNpgsqlCapQueries
    {
        public static Task<int> CountByTenantAsync<TEntity, TTenant>(
            DbContext context,
            TTenant targetTenantValue,
            CancellationToken cancellationToken)
            where TEntity : class =>
            context.Set<TEntity>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .CountAsync(BuildTenantPredicate<TEntity, TTenant>(targetTenantValue), cancellationToken);

        public static int CountByTenantSync<TEntity, TTenant>(DbContext context, TTenant targetTenantValue)
            where TEntity : class =>
            context.Set<TEntity>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Count(BuildTenantPredicate<TEntity, TTenant>(targetTenantValue));

        public static async Task<List<string?>> ReadSitesByTenantAsync<TEntity, TTenant, TSite>(
            DbContext context,
            TTenant targetTenantValue,
            string sitePropertyName,
            CancellationToken cancellationToken)
            where TEntity : class
        {
            List<TSite> values = await QueryTenantSiteValues<TEntity, TTenant, TSite>(
                    context,
                    targetTenantValue,
                    sitePropertyName)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return values.Select(static v => ExtractTrimmedSiteOrString(v)).ToList();
        }

        public static List<string?> ReadSitesByTenantSync<TEntity, TTenant, TSite>(
            DbContext context,
            TTenant targetTenantValue,
            string sitePropertyName)
            where TEntity : class =>
            QueryTenantSiteValues<TEntity, TTenant, TSite>(context, targetTenantValue, sitePropertyName)
                .AsEnumerable()
                .Select(static v => ExtractTrimmedSiteOrString(v))
                .ToList();

        private static IQueryable<TSite> QueryTenantSiteValues<TEntity, TTenant, TSite>(
            DbContext context,
            TTenant targetTenantValue,
            string sitePropertyName)
            where TEntity : class =>
            context.Set<TEntity>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(BuildTenantPredicate<TEntity, TTenant>(targetTenantValue))
                .Select(BuildSiteSelector<TEntity, TSite>(sitePropertyName));

        private static Expression<Func<TEntity, bool>> BuildTenantPredicate<TEntity, TTenant>(TTenant targetTenantValue)
        {
            ParameterExpression param = Expression.Parameter(typeof(TEntity), "e");
            MethodCallExpression efProp = Expression.Call(
                typeof(EF),
                nameof(EF.Property),
                [typeof(TTenant)],
                param,
                Expression.Constant(StandaloneTenantModelExtensions.TenantPropertyName));
            BinaryExpression body = Expression.Equal(efProp, Expression.Constant(targetTenantValue, typeof(TTenant)));
            return Expression.Lambda<Func<TEntity, bool>>(body, param);
        }

        private static Expression<Func<TEntity, TSite>> BuildSiteSelector<TEntity, TSite>(string sitePropertyName)
        {
            ParameterExpression param = Expression.Parameter(typeof(TEntity), "e");
            MethodCallExpression efProp = Expression.Call(
                typeof(EF),
                nameof(EF.Property),
                [typeof(TSite)],
                param,
                Expression.Constant(sitePropertyName));
            return Expression.Lambda<Func<TEntity, TSite>>(efProp, param);
        }
    }
}
