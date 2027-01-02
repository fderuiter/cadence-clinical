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
public partial class GxPAuditInterceptor(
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
        bool inAmbientServiceScope = AmbientAuditActorScope.Current is not null
            && currentUser.StartsWith(AuditServiceAccount.Prefix, StringComparison.Ordinal);

        foreach (var entry in context.ChangeTracker.Entries<IGxPAuditable>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity is AggregateRootBase addedAgg)
                {
                    addedAgg.CreatedAt = now;
                    addedAgg.CreatedBy = inAmbientServiceScope && !string.IsNullOrWhiteSpace(addedAgg.CreatedBy)
                        ? addedAgg.CreatedBy
                        : currentUser;
                    addedAgg.VersionIndex = 1;
                }
                else
                {
                    if (entry.Metadata.FindProperty(nameof(IGxPAuditable.CreatedAt)) is { } createdAtProp
                        && createdAtProp.ClrType == typeof(DateTime))
                    {
                        entry.Property(createdAtProp.Name).CurrentValue = now;
                    }

                    if (entry.Metadata.FindProperty(nameof(IGxPAuditable.CreatedBy)) is { } createdByProp
                        && createdByProp.ClrType == typeof(string))
                    {
                        var createdByEntry = entry.Property(createdByProp.Name);
                        string? existingCreatedBy = createdByEntry.CurrentValue as string;
                        createdByEntry.CurrentValue = inAmbientServiceScope && !string.IsNullOrWhiteSpace(existingCreatedBy)
                            ? existingCreatedBy
                            : currentUser;
                    }

                    if (entry.Metadata.FindProperty(nameof(IGxPAuditable.VersionIndex)) is { } addedVersionProp)
                    {
                        var addedVersionEntry = entry.Property(addedVersionProp.Name);
                        if (addedVersionProp.ClrType == typeof(long) && (addedVersionEntry.CurrentValue is not long v || v <= 0))
                        {
                            addedVersionEntry.CurrentValue = 1L;
                        }
                        else if (addedVersionProp.ClrType == typeof(int) && (addedVersionEntry.CurrentValue is not int iv || iv <= 0))
                        {
                            addedVersionEntry.CurrentValue = 1;
                        }
                    }
                }
            }
            else if (entry.State == EntityState.Modified)
            {
                if (entry.Entity is AggregateRootBase modifiedAgg)
                {
                    modifiedAgg.ModifiedAt = now;
                    modifiedAgg.ModifiedBy = currentUser;
                }

                if (entry.Metadata.FindProperty(nameof(IGxPAuditable.ModifiedAt)) is { } modifiedAtProp
                    && (modifiedAtProp.ClrType == typeof(DateTime?) || modifiedAtProp.ClrType == typeof(DateTime)))
                {
                    entry.Property(modifiedAtProp.Name).CurrentValue = now;
                }

                if (entry.Metadata.FindProperty(nameof(IGxPAuditable.ModifiedBy)) is { } modifiedByProp
                    && modifiedByProp.ClrType == typeof(string))
                {
                    entry.Property(modifiedByProp.Name).CurrentValue = currentUser;
                }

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
}
