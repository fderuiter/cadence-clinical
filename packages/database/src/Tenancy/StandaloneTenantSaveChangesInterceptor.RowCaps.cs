using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Security.Authentication;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Cadence.Database.Tenancy;

public sealed partial class StandaloneTenantSaveChangesInterceptor
{
    private const string ParticipantCapAdvisoryLockNamespace = "standalone:participant_cap";
    private const string SiteCapAdvisoryLockNamespace = "standalone:site_cap";

    private static readonly ConcurrentDictionary<IModel, string?> CtmsDistinctSitesSqlCache = new();

    private static readonly MethodInfo CountByGuidTenantAsyncMethod =
        typeof(NonNpgsqlCapQueries).GetMethod(
            nameof(NonNpgsqlCapQueries.CountByGuidTenantAsync),
            BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo CountByGuidTenantSyncMethod =
        typeof(NonNpgsqlCapQueries).GetMethod(
            nameof(NonNpgsqlCapQueries.CountByGuidTenantSync),
            BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo ReadSitesByTenantAsyncMethod =
        typeof(NonNpgsqlCapQueries).GetMethod(
            nameof(NonNpgsqlCapQueries.ReadSitesByTenantAsync),
            BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo ReadSitesByTenantSyncMethod =
        typeof(NonNpgsqlCapQueries).GetMethod(
            nameof(NonNpgsqlCapQueries.ReadSitesByTenantSync),
            BindingFlags.Public | BindingFlags.Static)!;

    private static async ValueTask EnforceTenantRowCountCapsAsync(
        DbContext context,
        Guid targetTenantId,
        IReadOnlyList<EntityEntry> tenantEntries,
        TenantScopingCaps scoping,
        CancellationToken cancellationToken)
    {
        string contextName = context.GetType().Name;
        if (string.Equals(contextName, "ExecutionDbContext", StringComparison.Ordinal))
        {
            await EnforceExecutionParticipantCapAsync(context, targetTenantId, tenantEntries, scoping, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (string.Equals(contextName, "CtmsDbContext", StringComparison.Ordinal))
        {
            await EnforceCtmsSiteCapAsync(context, targetTenantId, tenantEntries, scoping, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static void EnforceTenantRowCountCapsSync(
        DbContext context,
        Guid targetTenantId,
        IReadOnlyList<EntityEntry> tenantEntries,
        TenantScopingCaps scoping)
    {
        string contextName = context.GetType().Name;
        if (string.Equals(contextName, "ExecutionDbContext", StringComparison.Ordinal))
        {
            EnforceExecutionParticipantCapSync(context, targetTenantId, tenantEntries, scoping);
        }
        else if (string.Equals(contextName, "CtmsDbContext", StringComparison.Ordinal))
        {
            EnforceCtmsSiteCapSync(context, targetTenantId, tenantEntries, scoping);
        }
    }

    private static async ValueTask EnforceExecutionParticipantCapAsync(
        DbContext context,
        Guid targetTenantId,
        IReadOnlyList<EntityEntry> tenantEntries,
        TenantScopingCaps scoping,
        CancellationToken cancellationToken)
    {
        int addedSubjects = tenantEntries.Count(static e =>
            e.State == EntityState.Added
            && string.Equals(e.Metadata.ClrType.Name, "ClinicalSubject", StringComparison.Ordinal));
        if (addedSubjects == 0)
        {
            return;
        }

        IEntityType? subjectEntityType = context.Model.GetEntityTypes().FirstOrDefault(static t =>
            string.Equals(t.ClrType.Name, "ClinicalSubject", StringComparison.Ordinal));
        if (subjectEntityType is null)
        {
            return;
        }

        int persistedCount;
        if (context.Database.IsNpgsql())
        {
            EnsureActiveNpgsqlTransaction(context);
            string tenantKey = targetTenantId.ToString("D");
            string lockNamespace = ParticipantCapAdvisoryLockNamespace;
            await context.Database
                .ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock(hashtext({tenantKey}), hashtext({lockNamespace}))",
                    cancellationToken)
                .ConfigureAwait(false);

            string countSql = BuildTenantRowCountSql(subjectEntityType);
            persistedCount = await context.Database
                .SqlQueryRaw<int>(countSql, targetTenantId)
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var task = (Task<int>)CountByGuidTenantAsyncMethod
                .MakeGenericMethod(subjectEntityType.ClrType)
                .Invoke(null, [context, targetTenantId, cancellationToken])!;
            persistedCount = await task.ConfigureAwait(false);
        }

        int projectedTotal = persistedCount + addedSubjects;
        if (projectedTotal > scoping.ParticipantCount)
        {
            throw new InvalidOperationException(
                $"{CommercialErrors.ScopingCapExceeded.Code}: Workspace participant count ({projectedTotal}) exceeds the subscription cap ({scoping.ParticipantCount}). Upgrade your workspace subscription to enroll additional participants.");
        }
    }

    private static void EnforceExecutionParticipantCapSync(
        DbContext context,
        Guid targetTenantId,
        IReadOnlyList<EntityEntry> tenantEntries,
        TenantScopingCaps scoping)
    {
        int addedSubjects = tenantEntries.Count(static e =>
            e.State == EntityState.Added
            && string.Equals(e.Metadata.ClrType.Name, "ClinicalSubject", StringComparison.Ordinal));
        if (addedSubjects == 0)
        {
            return;
        }

        IEntityType? subjectEntityType = context.Model.GetEntityTypes().FirstOrDefault(static t =>
            string.Equals(t.ClrType.Name, "ClinicalSubject", StringComparison.Ordinal));
        if (subjectEntityType is null)
        {
            return;
        }

        int persistedCount;
        if (context.Database.IsNpgsql())
        {
            EnsureActiveNpgsqlTransaction(context);
            string tenantKey = targetTenantId.ToString("D");
            string lockNamespace = ParticipantCapAdvisoryLockNamespace;
            context.Database.ExecuteSqlInterpolated(
                $"SELECT pg_advisory_xact_lock(hashtext({tenantKey}), hashtext({lockNamespace}))");

            string countSql = BuildTenantRowCountSql(subjectEntityType);
            persistedCount = context.Database
                .SqlQueryRaw<int>(countSql, targetTenantId)
                .Single();
        }
        else
        {
            persistedCount = (int)CountByGuidTenantSyncMethod
                .MakeGenericMethod(subjectEntityType.ClrType)
                .Invoke(null, [context, targetTenantId])!;
        }

        int projectedTotal = persistedCount + addedSubjects;
        if (projectedTotal > scoping.ParticipantCount)
        {
            throw new InvalidOperationException(
                $"{CommercialErrors.ScopingCapExceeded.Code}: Workspace participant count ({projectedTotal}) exceeds the subscription cap ({scoping.ParticipantCount}). Upgrade your workspace subscription to enroll additional participants.");
        }
    }

    private static async ValueTask EnforceCtmsSiteCapAsync(
        DbContext context,
        Guid targetTenantId,
        IReadOnlyList<EntityEntry> tenantEntries,
        TenantScopingCaps scoping,
        CancellationToken cancellationToken)
    {
        HashSet<string> incomingSites = CollectIncomingOperationalSites(tenantEntries);
        if (incomingSites.Count == 0)
        {
            return;
        }

        List<string?> persistedSites;
        if (context.Database.IsNpgsql())
        {
            EnsureActiveNpgsqlTransaction(context);
            string tenantKey = targetTenantId.ToString("D");
            string lockNamespace = SiteCapAdvisoryLockNamespace;
            await context.Database
                .ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock(hashtext({tenantKey}), hashtext({lockNamespace}))",
                    cancellationToken)
                .ConfigureAwait(false);

            string? unionSql = CtmsDistinctSitesSqlCache.GetOrAdd(context.Model, BuildCtmsDistinctSitesUnionSql);
            persistedSites = unionSql is not null
                ? (await context.Database
                    .SqlQueryRaw<string>(unionSql, targetTenantId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .Cast<string?>()
                    .ToList()
                : [];
        }
        else
        {
            persistedSites = await QueryDistinctTenantSitesNonNpgsqlAsync(context, targetTenantId, cancellationToken)
                .ConfigureAwait(false);
        }

        AssertDistinctSiteCap(incomingSites, persistedSites, scoping.SiteCount);
    }

    private static void EnforceCtmsSiteCapSync(
        DbContext context,
        Guid targetTenantId,
        IReadOnlyList<EntityEntry> tenantEntries,
        TenantScopingCaps scoping)
    {
        HashSet<string> incomingSites = CollectIncomingOperationalSites(tenantEntries);
        if (incomingSites.Count == 0)
        {
            return;
        }

        List<string?> persistedSites;
        if (context.Database.IsNpgsql())
        {
            EnsureActiveNpgsqlTransaction(context);
            string tenantKey = targetTenantId.ToString("D");
            string lockNamespace = SiteCapAdvisoryLockNamespace;
            context.Database.ExecuteSqlInterpolated(
                $"SELECT pg_advisory_xact_lock(hashtext({tenantKey}), hashtext({lockNamespace}))");

            string? unionSql = CtmsDistinctSitesSqlCache.GetOrAdd(context.Model, BuildCtmsDistinctSitesUnionSql);
            persistedSites = unionSql is not null
                ? context.Database
                    .SqlQueryRaw<string>(unionSql, targetTenantId)
                    .ToList()
                    .Cast<string?>()
                    .ToList()
                : [];
        }
        else
        {
            persistedSites = QueryDistinctTenantSitesNonNpgsqlSync(context, targetTenantId);
        }

        AssertDistinctSiteCap(incomingSites, persistedSites, scoping.SiteCount);
    }

    private static HashSet<string> CollectIncomingOperationalSites(IReadOnlyList<EntityEntry> tenantEntries)
    {
        var incomingSites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (EntityEntry entry in tenantEntries)
        {
            if (StandaloneTenantModelExtensions.IsImmutableStandaloneHistoryEntity(entry.Metadata))
            {
                continue;
            }

            string? siteValue = TryReadCurrentOrOriginalString(entry, "SiteId")
                ?? TryReadCurrentOrOriginalString(entry, "SiteCode");
            if (!string.IsNullOrWhiteSpace(siteValue))
            {
                incomingSites.Add(siteValue);
            }
        }

        return incomingSites;
    }

    private static void AssertDistinctSiteCap(
        HashSet<string> incomingSites,
        List<string?> persistedSites,
        int siteCap)
    {
        var distinctSites = new HashSet<string>(incomingSites, StringComparer.OrdinalIgnoreCase);
        foreach (string? site in persistedSites)
        {
            if (!string.IsNullOrWhiteSpace(site))
            {
                distinctSites.Add(site.Trim());
            }
        }

        if (distinctSites.Count > siteCap)
        {
            throw new InvalidOperationException(
                $"{CommercialErrors.ScopingCapExceeded.Code}: Workspace distinct site count ({distinctSites.Count}) exceeds the subscription cap ({siteCap}). Upgrade your workspace subscription to activate additional sites.");
        }
    }

    private static void EnsureActiveNpgsqlTransaction(DbContext context)
    {
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                $"{CommercialErrors.ScopingCapExceeded.Code}: standalone row-count cap enforcement on PostgreSQL requires an active database transaction.");
        }
    }
}
