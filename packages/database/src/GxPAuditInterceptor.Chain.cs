using System.Linq.Expressions;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Database;

public partial class GxPAuditInterceptor
{
    private sealed record AuditLogEntryDraft(
        string EntityName,
        string EntityId,
        string Action,
        DateTime Timestamp,
        string UserId,
        string ReasonForChange,
        long VersionIndex,
        string? ChangesJson);

    private sealed record ChainTipRow(string EntityName, string BlockHash);

    /// <summary>
    /// Appends entries to their EntityName chain: the predecessor is the latest entry added in this save for that
    /// name, otherwise the persisted chain tip (the entry no other entry names as its predecessor).
    /// </summary>
    private sealed class AuditChainCursor(DbContext context)
    {
        private readonly Dictionary<string, string> _tips = new(StringComparer.Ordinal);

        public List<AuditLogEntry> Added { get; } = [];

        /// <summary>
        /// Seeds tips from direct <see cref="AuditLogEntry"/> rows already staged in the current
        /// <see cref="DbContext"/> (for example via <c>IGxPMerkleAuditService.StageAppendAsync</c>) so
        /// interceptor-generated entries for the same <see cref="AuditLogEntry.EntityName"/> chain onto
        /// the staged tip instead of forking from the persisted database tip.
        /// </summary>
        public void SeedDirectEntryTips(IReadOnlyList<EntityEntry<AuditLogEntry>> directAuditEntries)
        {
            if (directAuditEntries.Count == 0)
            {
                return;
            }

            foreach (IGrouping<string, AuditLogEntry> group in directAuditEntries
                .Select(static e => e.Entity)
                .Where(static e => !string.IsNullOrWhiteSpace(e.EntityName) && !string.IsNullOrWhiteSpace(e.BlockHash))
                .GroupBy(static e => e.EntityName, StringComparer.Ordinal))
            {
                var predecessors = new HashSet<string>(
                    group.Select(static e => e.PredecessorHash),
                    StringComparer.Ordinal);
                AuditLogEntry tip = group
                    .Where(e => !predecessors.Contains(e.BlockHash))
                    .OrderByDescending(static e => e.VersionIndex)
                    .ThenByDescending(static e => e.Timestamp)
                    .ThenByDescending(static e => e.Id)
                    .FirstOrDefault()
                    ?? group
                        .OrderByDescending(static e => e.VersionIndex)
                        .ThenByDescending(static e => e.Timestamp)
                        .ThenByDescending(static e => e.Id)
                        .First();

                _tips[group.Key] = tip.BlockHash;
            }
        }

        public async Task PrefetchTipsAsync(
            IEnumerable<string> entityNames,
            Guid? targetTenantId,
            CancellationToken cancellationToken)
        {
            var missingNames = entityNames
                .Where(n => !_tips.ContainsKey(n))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
            if (missingNames.Count == 0)
            {
                return;
            }

            foreach (string name in missingNames)
            {
                _tips[name] = AuditLogEntry.GenesisPredecessorHash;
            }

            IQueryable<AuditLogEntry> combined = BuildTipSubquery(context, missingNames[0], targetTenantId);
            for (int i = 1; i < missingNames.Count; i++)
            {
                combined = combined.Concat(BuildTipSubquery(context, missingNames[i], targetTenantId));
            }

            List<ChainTipRow> persistedTips = await combined
                .Select(e => new ChainTipRow(e.EntityName, e.BlockHash))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (ChainTipRow tip in persistedTips)
            {
                _tips[tip.EntityName] = tip.BlockHash;
            }
        }

        public void Append(AuditLogEntryDraft draft)
        {
            string predecessorHash = _tips.TryGetValue(draft.EntityName, out string? cachedTip)
                ? cachedTip
                : AuditLogEntry.GenesisPredecessorHash;

            string blockHash = AuditLogEntry.ComputeBlockHash(
                draft.EntityName, draft.EntityId, draft.Action, draft.Timestamp, draft.UserId,
                draft.VersionIndex, draft.ChangesJson, predecessorHash);

            var logEntry = new AuditLogEntry
            {
                EntityName = draft.EntityName,
                EntityId = draft.EntityId,
                Action = draft.Action,
                Timestamp = draft.Timestamp,
                UserId = draft.UserId,
                ReasonForChange = draft.ReasonForChange,
                VersionIndex = draft.VersionIndex,
                ChangesJson = draft.ChangesJson,
                PredecessorHash = predecessorHash,
                BlockHash = blockHash,
            };
            context.Add(logEntry);

            _tips[draft.EntityName] = blockHash;
            Added.Add(logEntry);
        }

        private static IQueryable<AuditLogEntry> BuildTipSubquery(DbContext context, string entityName, Guid? targetTenantId)
        {
            string name = entityName;
            IQueryable<AuditLogEntry> entries = ApplyTenantFilter(
                context,
                context.Set<AuditLogEntry>().AsNoTracking(),
                targetTenantId);
            return entries
                .Where(e => e.EntityName == name)
                .Where(e => !entries.Any(sub => sub.EntityName == name && sub.PredecessorHash == e.BlockHash))
                .OrderByDescending(e => e.Timestamp)
                .ThenByDescending(e => e.VersionIndex)
                .ThenByDescending(e => e.Id)
                .Take(1);
        }

        private static IQueryable<AuditLogEntry> ApplyTenantFilter(
            DbContext context,
            IQueryable<AuditLogEntry> query,
            Guid? targetTenantId)
        {
            if (targetTenantId is not Guid tid || tid == Guid.Empty)
            {
                return query;
            }

            Microsoft.EntityFrameworkCore.Metadata.IProperty? tenantProp = context.Model
                .FindEntityType(typeof(AuditLogEntry))
                ?.FindProperty(Tenancy.StandaloneTenantModelExtensions.TenantPropertyName);
            if (tenantProp is null)
            {
                return query;
            }

            if (tenantProp.ClrType == typeof(Guid))
            {
                return query.Where(e => EF.Property<Guid>(e, Tenancy.StandaloneTenantModelExtensions.TenantPropertyName) == tid);
            }

            if (tenantProp.ClrType == typeof(Guid?))
            {
                return query.Where(e => EF.Property<Guid?>(e, Tenancy.StandaloneTenantModelExtensions.TenantPropertyName) == tid);
            }

            object? typedTenant = Activator.CreateInstance(tenantProp.ClrType, tid);
            ParameterExpression param = Expression.Parameter(typeof(AuditLogEntry), "e");
            MethodCallExpression propAccess = Expression.Call(
                typeof(EF),
                nameof(EF.Property),
                [tenantProp.ClrType],
                param,
                Expression.Constant(Tenancy.StandaloneTenantModelExtensions.TenantPropertyName));
            BinaryExpression equals = Expression.Equal(propAccess, Expression.Constant(typedTenant, tenantProp.ClrType));
            return query.Where(Expression.Lambda<Func<AuditLogEntry, bool>>(equals, param));
        }
    }

    private static async Task AcquirePostgresAuditChainLocksAsync(
        DbContext context,
        Guid targetTenantId,
        IEnumerable<string> entityNames,
        CancellationToken cancellationToken)
    {
        if (!context.Database.IsNpgsql())
        {
            return;
        }

        string schemaName = context.Model.GetDefaultSchema() ?? "public";
        var orderedNames = entityNames
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static n => n, StringComparer.Ordinal)
            .ToList();

        foreach (string entityName in orderedNames)
        {
            string lockKey = $"{schemaName}|{targetTenantId:D}|{entityName}";
            await context.Database
                .ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static string BuildEntityId(EntityEntry<IGxPAuditable> entry)
    {
        var primaryKey = entry.Metadata.FindPrimaryKey();
        if (primaryKey is null)
        {
            return string.Empty;
        }

        return string.Join(
            ":",
            primaryKey.Properties.Select(p => entry.Property(p.Name).CurrentValue?.ToString() ?? string.Empty));
    }
}
