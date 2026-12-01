using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Tenancy;
using Cadence.Security.Authentication;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Cadence.Database.Tenancy;

/// <summary>
/// Stamps the verified caller tenant UUID onto every newly added tenant-scoped record, prevents cross-tenant
/// mutation on updates (K-ID-2, ADR-2250, ADR-2514), and enforces signed <c>TenantReadOnly</c>,
/// <c>ProductFamilies</c>, and <c>TenantScoping</c> commercial posture on standalone persistence.
/// </summary>
public sealed class StandaloneTenantSaveChangesInterceptor : SaveChangesInterceptor
{
    public static readonly StandaloneTenantSaveChangesInterceptor Instance = new();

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

    private static readonly ProductFamily[] BlueprintFamilies = [ProductFamily.Blueprint];
    private static readonly ProductFamily[] OrbitFamilies = [ProductFamily.Orbit];
    private static readonly ProductFamily[] EngageFamilies = [ProductFamily.Engage];
    private static readonly ProductFamily[] VigilFamilies = [ProductFamily.Vigil];
    private static readonly ProductFamily[] LensFamilies = [ProductFamily.Lens];
    private static readonly ProductFamily[] AssureFamilies = [ProductFamily.Assure];
    private static readonly ProductFamily[] InteropFamilies = [ProductFamily.Capture, ProductFamily.Lens];
    private static readonly ProductFamily[] ExecutionFamilies =
    [
        ProductFamily.Capture,
        ProductFamily.Allocate,
        ProductFamily.Vigil,
        ProductFamily.Lens,
        ProductFamily.Orbit,
    ];
    private static readonly ProductFamily[] AnyFamilies =
    [
        ProductFamily.Blueprint,
        ProductFamily.Capture,
        ProductFamily.Orbit,
        ProductFamily.Engage,
        ProductFamily.Allocate,
        ProductFamily.Vigil,
        ProductFamily.Lens,
        ProductFamily.Assure,
    ];

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        if (eventData.Context is { } context)
        {
            var ext = context.GetService<IDbContextOptions>()?.FindExtension<StandaloneTenantOptionsExtension>();
            Guid? tenantId = ext?.TenantAccessor?.GetCurrentTenantId();
            (Guid targetTenantId, List<EntityEntry> tenantEntries) = StampTenantIdsCore(context, ext, tenantId, forceResolveForAuditEntries: false);
            if (tenantEntries.Count > 0
                && ext?.TenantAccessor is { IsSystemSuppressed: false, IsHttpWriteExemptFromExpiry: false, CurrentTenantScoping: { } scoping })
            {
                EnforceTenantRowCountCapsSync(context, targetTenantId, tenantEntries, scoping);
            }

            Cadence.Database.Concurrency.StandaloneConcurrencyTokenInterceptor.IncrementConcurrencyTokens(context);
        }

        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context && !HasRegisteredGxPAuditInterceptor(context))
        {
            await StampTenantIdsAsync(context, cancellationToken).ConfigureAwait(false);
            Cadence.Database.Concurrency.StandaloneConcurrencyTokenInterceptor.IncrementConcurrencyTokens(context);
        }

        return await base.SavingChangesAsync(eventData, result, cancellationToken).ConfigureAwait(false);
    }

    internal static bool HasRegisteredGxPAuditInterceptor(DbContext context) =>
        context.GetService<IDbContextOptions>()?
            .FindExtension<CoreOptionsExtension>()?
            .Interceptors?
            .OfType<GxPAuditInterceptor>()
            .Any() is true;

    internal static async ValueTask<Guid> StampTenantIdsAsync(
        DbContext context,
        CancellationToken cancellationToken = default,
        bool forceResolveForAuditEntries = false)
    {
        var ext = context.GetService<IDbContextOptions>()?.FindExtension<StandaloneTenantOptionsExtension>();
        Guid? tenantId = ext?.TenantAccessor is not null
            ? await ext.TenantAccessor.GetCurrentTenantIdAsync(cancellationToken).ConfigureAwait(false)
            : null;
        (Guid targetTenantId, List<EntityEntry> tenantEntries) = StampTenantIdsCore(context, ext, tenantId, forceResolveForAuditEntries);
        if (tenantEntries.Count > 0
            && ext?.TenantAccessor is { IsSystemSuppressed: false, IsHttpWriteExemptFromExpiry: false, CurrentTenantScoping: { } scoping })
        {
            await EnforceTenantRowCountCapsAsync(context, targetTenantId, tenantEntries, scoping, cancellationToken).ConfigureAwait(false);
        }

        return targetTenantId;
    }

    internal static void StampAuditEntries(
        DbContext context,
        IReadOnlyList<Cadence.Core.Domain.Audit.AuditLogEntry> addedAuditEntries,
        Guid targetTenantId)
    {
        if (addedAuditEntries.Count == 0)
        {
            return;
        }

        var auditEntityType = context.Model.FindEntityType(typeof(Cadence.Core.Domain.Audit.AuditLogEntry));
        if (auditEntityType?.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName) is null)
        {
            return;
        }

        foreach (var auditEntry in addedAuditEntries)
        {
            StampAddedTenantProperty(context.Entry(auditEntry).Property(StandaloneTenantModelExtensions.TenantPropertyName), targetTenantId);
        }
    }

    private static (Guid TargetTenantId, List<EntityEntry> TenantEntries) StampTenantIdsCore(
        DbContext context,
        StandaloneTenantOptionsExtension? ext,
        Guid? resolvedTenantId,
        bool forceResolveForAuditEntries)
    {
        bool auditTableIsTenantScoped = forceResolveForAuditEntries
            && context.Model.FindEntityType(typeof(Cadence.Core.Domain.Audit.AuditLogEntry))?
                .FindProperty(StandaloneTenantModelExtensions.TenantPropertyName) is not null;

        bool hasTenantScopedWrite = auditTableIsTenantScoped
            || context.ChangeTracker.Entries()
                .Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                    && e.Metadata.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName) is not null);

        if (hasTenantScopedWrite && ext?.TenantAccessor is { IsSystemSuppressed: false } accessor)
        {
            if (accessor.IsCurrentTenantReadOnly && !accessor.IsHttpWriteExemptFromExpiry)
            {
                throw new InvalidOperationException(
                    $"{KernelErrors.SubscriptionExpired.Code}: cannot persist tenant-scoped standalone entities while workspace subscription is expired.");
            }

            if (!accessor.IsHttpProductFamilyExempt
                && accessor.CurrentTenantProductFamilies is { } activeFamilies
                && ResolveContextFamilies(context.GetType().Name) is { } requiredFamilies
                && !HasAnyFamily(activeFamilies, requiredFamilies))
            {
                string requiredList = string.Join(", ", requiredFamilies.Select(static f => f.ToString()));
                throw new InvalidOperationException(
                    $"{CommercialErrors.ProductFamilyNotEntitled.Code}: cannot persist tenant-scoped standalone entities in {context.GetType().Name} without an entitled product family ({requiredList}).");
            }
        }

        var tenantEntries = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified
                && e.Metadata.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName) is not null)
            .ToList();

        if (tenantEntries.Count == 0 && !auditTableIsTenantScoped)
        {
            return (Guid.Empty, tenantEntries);
        }

        if (tenantEntries.Count > 0
            && ext?.TenantAccessor is { IsSystemSuppressed: false, IsHttpWriteExemptFromExpiry: false, CurrentTenantScoping: { } scoping })
        {
            EnforceEntityScopingCaps(tenantEntries, scoping);
        }

        Guid targetTenantId;
        if (ext?.TenantAccessor is not null)
        {
            if (resolvedTenantId is { } activeTenant && activeTenant != Guid.Empty)
            {
                targetTenantId = activeTenant;
            }
            else if (!ext.IsRelational && !ext.TenantAccessor.HasHttpRequestWithoutTenant)
            {
                // In-memory test seeding scope without an HTTP request (e.g. SeedingScope.CreateSeedingScope).
                targetTenantId = Guid.Empty;
            }
            else
            {
                throw new InvalidOperationException(
                    "K-ID-2: cannot persist tenant-scoped standalone entities without an active verified tenant.");
            }
        }
        else
        {
            // Direct unit-test DbContext constructed without UseCadenceStandaloneTenancy.
            targetTenantId = Guid.Empty;
        }

        foreach (EntityEntry entry in tenantEntries)
        {
            PropertyEntry prop = entry.Property(StandaloneTenantModelExtensions.TenantPropertyName);
            if (entry.State == EntityState.Added)
            {
                StampAddedTenantProperty(prop, targetTenantId);
            }
            else if (entry.State == EntityState.Modified)
            {
                prop.IsModified = false;
            }
        }

        return (targetTenantId, tenantEntries);
    }

    private static void StampAddedTenantProperty(PropertyEntry prop, Guid targetTenantId)
    {
        if (prop.Metadata.ClrType == typeof(string))
        {
            if (targetTenantId != Guid.Empty)
            {
                prop.CurrentValue = targetTenantId.ToString("D");
            }
            else if (prop.CurrentValue is not string current || !Guid.TryParse(current, out _))
            {
                prop.CurrentValue = Guid.Empty.ToString("D");
            }
        }
        else if (prop.Metadata.ClrType == typeof(TenantId))
        {
            if (targetTenantId != Guid.Empty || prop.CurrentValue is not TenantId existingTenantId || existingTenantId.IsEmpty)
            {
                prop.CurrentValue = TenantId.FromGuid(targetTenantId);
            }
        }
        else
        {
            if (targetTenantId != Guid.Empty || prop.CurrentValue is not Guid existingGuid || existingGuid == Guid.Empty)
            {
                prop.CurrentValue = targetTenantId;
            }
        }
    }

    private static IReadOnlyList<ProductFamily>? ResolveContextFamilies(string contextTypeName) =>
        contextTypeName switch
        {
            "StudiesDbContext" or "ProtocolsDbContext" => BlueprintFamilies,
            "CtmsDbContext"
                or "EtmfDbContext"
                or "EisfDbContext"
                or "OrgDbContext"
                or "FileshareDbContext"
                or "PaymentsDbContext" => OrbitFamilies,
            "EconsentDbContext" => EngageFamilies,
            "SafetyDbContext" => VigilFamilies,
            "ImagingDbContext" => LensFamilies,
            "QualityDbContext" or "KnowledgeDbContext" or "TrainingDbContext" => AssureFamilies,
            "InteropDbContext" => InteropFamilies,
            "ExecutionDbContext" or "ExecutionModuleDbContext" => ExecutionFamilies,
            _ => AnyFamilies,
        };

    private static bool HasAnyFamily(IReadOnlyList<string> activeFamilies, IReadOnlyList<ProductFamily> requiredFamilies)
    {
        for (int i = 0; i < requiredFamilies.Count; i++)
        {
            string expected = requiredFamilies[i].ToString();
            for (int j = 0; j < activeFamilies.Count; j++)
            {
                if (string.Equals(activeFamilies[j], expected, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void EnforceEntityScopingCaps(IReadOnlyList<EntityEntry> tenantEntries, TenantScopingCaps scoping)
    {
        foreach (EntityEntry entry in tenantEntries)
        {
            if (scoping.Countries.Count > 0)
            {
                string? country = TryReadCurrentOrOriginalString(entry, "Country")
                    ?? TryReadCurrentOrOriginalString(entry, "CountryCode")
                    ?? TryReadCurrentOrOriginalString(entry, "IsoCountryCode");
                if (country is not null
                    && !scoping.Countries.Any(c => string.Equals(c, country, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException(
                        $"{CommercialErrors.ScopingCapExceeded.Code}: Country '{country}' is outside the workspace subscription's contracted countries ({string.Join(", ", scoping.Countries)}).");
                }
            }

            if (!string.IsNullOrWhiteSpace(scoping.StudyPhase))
            {
                string? phase = TryReadCurrentOrOriginalString(entry, "StudyPhase")
                    ?? TryReadCurrentOrOriginalString(entry, "Phase");
                if (phase is not null
                    && !string.Equals(phase, scoping.StudyPhase, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"{CommercialErrors.ScopingCapExceeded.Code}: Study phase '{phase}' does not match the workspace subscription's contracted phase ('{scoping.StudyPhase}').");
                }
            }

            if ((TryReadMutatedPositiveInt(entry, "StudyDurationMonths", out int duration)
                    || TryReadMutatedPositiveInt(entry, "PlannedDurationMonths", out duration))
                && duration > scoping.StudyDurationMonths)
            {
                throw new InvalidOperationException(
                    $"{CommercialErrors.ScopingCapExceeded.Code}: Study duration ({duration} months) exceeds the workspace subscription's contracted cap ({scoping.StudyDurationMonths} months).");
            }

            if ((TryReadMutatedPositiveInt(entry, "TargetSiteCount", out int sites)
                    || TryReadMutatedPositiveInt(entry, "PlannedSites", out sites)
                    || TryReadMutatedPositiveInt(entry, "SiteCount", out sites))
                && sites > scoping.SiteCount)
            {
                throw new InvalidOperationException(
                    $"{CommercialErrors.ScopingCapExceeded.Code}: Site count ({sites}) exceeds the workspace subscription's contracted cap ({scoping.SiteCount}).");
            }

            if ((TryReadMutatedPositiveInt(entry, "TargetEnrollment", out int participants)
                    || TryReadMutatedPositiveInt(entry, "PlannedEnrollment", out participants)
                    || TryReadMutatedPositiveInt(entry, "ParticipantCount", out participants))
                && participants > scoping.ParticipantCount)
            {
                throw new InvalidOperationException(
                    $"{CommercialErrors.ScopingCapExceeded.Code}: Participant count ({participants}) exceeds the workspace subscription's contracted cap ({scoping.ParticipantCount}).");
            }
        }
    }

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
        public static Task<int> CountByGuidTenantAsync<TEntity>(
            DbContext context,
            Guid targetTenantId,
            CancellationToken cancellationToken)
            where TEntity : class =>
            context.Set<TEntity>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .CountAsync(
                    e => EF.Property<Guid>(e, StandaloneTenantModelExtensions.TenantPropertyName) == targetTenantId,
                    cancellationToken);

        public static int CountByGuidTenantSync<TEntity>(DbContext context, Guid targetTenantId)
            where TEntity : class =>
            context.Set<TEntity>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Count(e => EF.Property<Guid>(e, StandaloneTenantModelExtensions.TenantPropertyName) == targetTenantId);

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

    private static string? TryReadCurrentOrOriginalString(EntityEntry entry, string propertyName)
    {
        if (entry.Metadata.FindProperty(propertyName) is not { } propMeta
            || (propMeta.ClrType != typeof(string) && propMeta.ClrType != typeof(KernelSiteCode)))
        {
            return null;
        }

        PropertyEntry prop = entry.Property(propertyName);
        if (ExtractTrimmedSiteOrString(prop.CurrentValue) is { } current)
        {
            return current;
        }

        if (entry.State == EntityState.Modified
            && !prop.IsModified
            && ExtractTrimmedSiteOrString(prop.OriginalValue) is { } original)
        {
            return original;
        }

        return null;
    }

    private static string? ExtractTrimmedSiteOrString(object? raw) =>
        raw switch
        {
            string s when !string.IsNullOrWhiteSpace(s) => s.Trim(),
            KernelSiteCode code => code.TrimmedOrNull,
            _ => null,
        };

    private static bool TryReadMutatedPositiveInt(EntityEntry entry, string propertyName, out int value)
    {
        value = 0;
        if (entry.Metadata.FindProperty(propertyName) is not { } propMeta
            || (propMeta.ClrType != typeof(int) && propMeta.ClrType != typeof(int?)))
        {
            return false;
        }

        PropertyEntry prop = entry.Property(propertyName);
        if (entry.State != EntityState.Added && !prop.IsModified)
        {
            return false;
        }

        if (prop.CurrentValue is int parsed && parsed > 0)
        {
            value = parsed;
            return true;
        }

        return false;
    }
}
