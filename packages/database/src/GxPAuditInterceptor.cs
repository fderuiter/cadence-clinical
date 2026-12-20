using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Database.Audit;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Cadence.Database;

/// <summary>
/// EF Core SaveChangesInterceptor enforcing 21 CFR Part 11 immutable audit trail fields and Merkle block hashing.
/// </summary>
public class GxPAuditInterceptor(
    Func<string> currentUserProvider,
    IClock clock,
    Func<string?>? currentReasonProvider = null,
    ILegalHoldGuard? legalHoldGuard = null) : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is null)
        {
            return await base.SavingChangesAsync(eventData, result, cancellationToken).ConfigureAwait(false);
        }

        DbContext context = eventData.Context;
        Concurrency.StandaloneConcurrencyTokenInterceptor.IncrementConcurrencyTokens(context);
        FlushStatefulAggregateOutbox(context);
        List<EntityEntry<AuditLogEntry>> directAuditEntries = context.ChangeTracker.Entries<AuditLogEntry>()
            .Where(static e => e.State == EntityState.Added)
            .ToList();
        if (!HasAuditedWork(context))
        {
            // Nothing audited in this save (e.g. outbox bookkeeping or direct Merkle audit appends), so there is no actor to resolve.
            Guid fallbackTenantId = await Tenancy.StandaloneTenantSaveChangesInterceptor
                .StampTenantIdsAsync(context, cancellationToken)
                .ConfigureAwait(false);
            PendingProductWriteReceipts.RecordDirectAuditEntries(context, fallbackTenantId, directAuditEntries);
            return await base.SavingChangesAsync(eventData, result, cancellationToken).ConfigureAwait(false);
        }

        Guid targetTenantId = await Tenancy.StandaloneTenantSaveChangesInterceptor
            .StampTenantIdsAsync(context, cancellationToken, forceResolveForAuditEntries: true)
            .ConfigureAwait(false);

        // Resolved only once something is audited; a provider with no actor throws here and the save fails.
        string currentUser = currentUserProvider();
        if (string.IsNullOrWhiteSpace(currentUser))
        {
            throw new InvalidOperationException("GxP audit entries require a non-empty authenticated caller or 'svc:' service account.");
        }

        DateTime now = AuditLogEntry.NormalizeTimestamp(clock.UtcNow.UtcDateTime);

        foreach (var entry in context.ChangeTracker.Entries<IGxPAuditable>())
        {
            if (entry.State == EntityState.Added && entry.Entity is AggregateRootBase addedAgg)
            {
                addedAgg.CreatedAt = now;
                addedAgg.CreatedBy = string.IsNullOrWhiteSpace(addedAgg.CreatedBy) ? currentUser : addedAgg.CreatedBy;
                addedAgg.VersionIndex = 1;
            }
            else if (entry.State == EntityState.Modified)
            {
                // Non-concurrency-token VersionIndex properties still advance from OriginalValue + 1 here;
                // concurrency tokens were already incremented once above.
                var versionProp = entry.Metadata.FindProperty(nameof(IGxPAuditable.VersionIndex));
                if (versionProp is { IsConcurrencyToken: false })
                {
                    var propEntry = entry.Property(versionProp.Name);
                    if (versionProp.ClrType == typeof(long))
                    {
                        long baseline = propEntry.OriginalValue is long orig ? orig : 0L;
                        propEntry.CurrentValue = baseline + 1L;
                    }
                    else if (versionProp.ClrType == typeof(int))
                    {
                        int baseline = propEntry.OriginalValue is int orig ? orig : 0;
                        propEntry.CurrentValue = baseline + 1;
                    }
                }
            }
        }

        // Snapshot to a list before mutating the change tracker (context.Add below).
        var auditableEntries = context.ChangeTracker.Entries<IGxPAuditable>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        IReadOnlyList<DispositionDecisionRecord> pendingClearDispositions = await GxPDeletionDispositionGuard.EnforceAsync(
            auditableEntries,
            targetTenantId,
            currentUser,
            clock.UtcNow,
            legalHoldGuard,
            BuildEntityId,
            cancellationToken).ConfigureAwait(false);

        // This interceptor is the only audit writer, so there is exactly one entry per changed entity per save
        // and one chain per EntityName (the aggregate's CLR type name). Semantic actions recorded through
        // AuditActions label the matching entity's entry; any left over become action-only entries.
        var actions = AuditActions.Drain(context);
        var chain = new AuditChainCursor(context);
        InFlight.AddOrUpdate(context, new SaveAttempt(actions.ToList(), chain.Added, pendingClearDispositions));

        string? scopedReason = AmbientAuditActorScope.Current?.ChangeReason;

        var drafts = new List<AuditLogEntryDraft>(auditableEntries.Count + actions.Count);
        foreach (var entry in auditableEntries)
        {
            string entityName = entry.Metadata.ClrType.Name;
            string entityId = BuildEntityId(entry);
            string changesJson = JsonSerializer.Serialize(
                entry.Properties.ToDictionary(p => p.Metadata.Name, p => p.CurrentValue));

            AuditAction? action = TakeAction(actions, entityName, entityId);
            string resolvedReason = ResolveReasonForChange(
                action?.ReasonForChange,
                entry.Entity.ReasonForChange,
                scopedReason,
                currentReasonProvider);

            drafts.Add(new AuditLogEntryDraft(
                entityName,
                entityId,
                action?.Action ?? entry.State.ToString(),
                now,
                action?.UserId ?? currentUser,
                resolvedReason,
                entry.Entity.VersionIndex,
                changesJson));
        }

        // Actions with no changed entity (a blocked attempt, an activation that changes no row) are still
        // audit events: they join the same entity-name chain with version index 0.
        foreach (AuditAction action in actions)
        {
            drafts.Add(new AuditLogEntryDraft(
                action.EntityName,
                action.EntityId,
                action.Action,
                now,
                action.UserId,
                action.ReasonForChange,
                0,
                action.ChangesJson));
        }

        await AcquirePostgresAuditChainLocksAsync(
                context,
                targetTenantId,
                drafts.Select(d => d.EntityName),
                cancellationToken)
            .ConfigureAwait(false);
        chain.SeedDirectEntryTips(directAuditEntries);
        await chain.PrefetchTipsAsync(drafts.Select(d => d.EntityName), targetTenantId, cancellationToken).ConfigureAwait(false);
        foreach (AuditLogEntryDraft draft in drafts)
        {
            chain.Append(draft);
        }

        Tenancy.StandaloneTenantSaveChangesInterceptor.StampAuditEntries(context, chain.Added, targetTenantId);
        PendingProductWriteReceipts.Record(context, targetTenantId, chain.Added);
        PendingProductWriteReceipts.RecordDirectAuditEntries(context, targetTenantId, directAuditEntries);
        return await base.SavingChangesAsync(eventData, result, cancellationToken).ConfigureAwait(false);
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<DispositionDecisionRecord>? pendingClearDispositions = null;
        if (eventData.Context is not null)
        {
            if (InFlight.TryGetValue(eventData.Context, out SaveAttempt? attempt))
            {
                pendingClearDispositions = attempt.PendingClearDispositions;
            }

            InFlight.Remove(eventData.Context);
        }

        if (legalHoldGuard is not null && pendingClearDispositions is { Count: > 0 })
        {
            foreach (DispositionDecisionRecord decision in pendingClearDispositions)
            {
                await legalHoldGuard
                    .RecordDispositionDecisionAsync(decision, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return await base.SavedChangesAsync(eventData, result, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A failed save leaves its changes pending, and the caller may retry it. Undo this attempt's audit work so
    /// the retry writes each entry once: detach the entries it added and put its semantic actions back.
    /// </summary>
    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        RollBackAttempt(eventData.Context);
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        RollBackAttempt(eventData.Context);
        return base.SaveChangesCanceledAsync(eventData, cancellationToken);
    }

    private static readonly ConditionalWeakTable<DbContext, SaveAttempt> InFlight = new();

    private sealed record SaveAttempt(
        List<AuditAction> Actions,
        List<AuditLogEntry> AddedEntries,
        IReadOnlyList<DispositionDecisionRecord> PendingClearDispositions);

    private static void RollBackAttempt(DbContext? context)
    {
        PendingProductWriteReceipts.Clear(context);
        if (context is null || !InFlight.TryGetValue(context, out SaveAttempt? attempt))
        {
            return;
        }

        InFlight.Remove(context);
        foreach (AuditLogEntry added in attempt.AddedEntries)
        {
            context.Entry(added).State = EntityState.Detached;
        }

        AuditActions.Restore(context, attempt.Actions);
    }

    /// <summary>
    /// Synchronous saves cannot run the asynchronous chain lookup, so a synchronous save with anything to audit
    /// fails rather than committing without an audit entry. Saves with nothing to audit pass through.
    /// </summary>
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is not null && HasAuditedWork(eventData.Context))
        {
            throw new InvalidOperationException(
                "Audited changes must be saved with SaveChangesAsync so GxPAuditInterceptor can write their audit entries.");
        }

        return base.SavingChanges(eventData, result);
    }

    private static bool HasAuditedWork(DbContext context) =>
        context.Model.FindEntityType(typeof(AuditLogEntry)) is not null
        && (AuditActions.HasPending(context)
            || context.ChangeTracker.Entries<IGxPAuditable>().Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted));

    private static void FlushStatefulAggregateOutbox(DbContext context)
    {
        if (context.Model.FindEntityType(typeof(TransactionalOutboxMessage)) is null)
        {
            return;
        }

        var statefulAggregates = context.ChangeTracker.Entries<IStatefulAggregate>()
            .Select(e => e.Entity)
            .ToList();

        if (statefulAggregates.Count == 0)
        {
            return;
        }

        var outboxSet = context.Set<TransactionalOutboxMessage>();
        foreach (var aggregate in statefulAggregates)
        {
            if (aggregate.OutboxMessages.Count > 0)
            {
                foreach (var msg in aggregate.OutboxMessages)
                {
                    outboxSet.Add(msg);
                }

                aggregate.ClearDomainEvents();
            }
        }
    }

    private static string ResolveReasonForChange(
        string? actionReason,
        string? entityReason,
        string? scopedReason,
        Func<string?>? currentReasonProvider)
    {
        if (!string.IsNullOrWhiteSpace(actionReason))
        {
            return actionReason;
        }

        if (!string.IsNullOrWhiteSpace(entityReason))
        {
            return entityReason;
        }

        string? fallbackReason = currentReasonProvider is not null
            ? currentReasonProvider()
            : scopedReason;

        return fallbackReason ?? scopedReason ?? string.Empty;
    }

    private static AuditAction? TakeAction(List<AuditAction> actions, string entityName, string entityId)
    {
        int index = actions.FindIndex(a =>
            string.Equals(a.EntityName, entityName, StringComparison.Ordinal)
            && string.Equals(a.EntityId, entityId, StringComparison.Ordinal));
        if (index < 0)
        {
            return null;
        }

        AuditAction action = actions[index];
        actions.RemoveAt(index);
        return action;
    }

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
