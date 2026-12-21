using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Activity;
using Cadence.Kernel.Application.Activity;
using Cadence.Kernel.Background;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

namespace Cadence.Kernel.Persistence.Activity;

/// <summary>
/// One row of <c>kernel.activity_entries</c> (ADR-2485): a domain event as people see it, with the zoom path of its
/// subject at the time it happened, so a study's activity includes everything recorded under it. Insert-only.
/// </summary>
internal sealed class ActivityEntryRecord
{
    public TenantId TenantId { get; init; }
    public Guid EventId { get; init; }
    public DateTimeOffset Recorded { get; init; }
    public DateTimeOffset? OccurredValid { get; init; }
    public string ActorId { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Family { get; init; } = string.Empty;
    public string? SubjectKind { get; init; }
    public string? Subject { get; init; }

    /// <summary>Unversioned NodeRefs of the subject and every object above it on its zoom path, plus the tenant.</summary>
    public string[] Scope { get; init; } = [];

    public Guid CorrelationId { get; init; }
}

/// <summary>EF Core mapping for <see cref="ActivityEntryRecord"/>; RLS and the insert-only guards come from the migration.</summary>
internal sealed class ActivityEntryConfiguration : IEntityTypeConfiguration<ActivityEntryRecord>
{
    public void Configure(EntityTypeBuilder<ActivityEntryRecord> builder)
    {
        builder.ToTable("activity_entries");
        builder.HasKey(x => new { x.TenantId, x.EventId });
        builder.Property(x => x.ActorId).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Type).HasMaxLength(128).IsRequired();
        builder.Property(x => x.Family).HasMaxLength(32).IsRequired();
        builder.Property(x => x.SubjectKind).HasMaxLength(48);
        builder.Property(x => x.Subject).HasMaxLength(128);
        builder.PrimitiveCollection(x => x.Scope).HasColumnType("text[]").IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.Recorded, x.EventId }).IsDescending(false, true, true);
        builder.HasIndex(x => x.Scope).HasMethod("gin");
        builder.HasOne<Domain.Entities.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Projects domain events from the outbox into <c>activity_entries</c>, one tenant at a time (ADR-2485 §4.2). It is
/// idempotent (an event already projected is skipped) and re-reads a look-back window before its high-water mark, so an
/// event whose transaction committed late is still projected. It never changes the outbox or the events.
/// </summary>
internal sealed class KernelActivityProjector(
    KernelTenantDbContextFactory contexts,
    IKernelNavigator navigator,
    KernelBackgroundOptions options)
{
    /// <summary>Projects every tenant; returns how many entries were written.</summary>
    public async Task<int> ProjectAllAsync(CancellationToken cancellationToken)
    {
        var written = 0;
        foreach (var tenant in await contexts.ListTenantsAsync(cancellationToken).ConfigureAwait(false))
        {
            written += await ProjectAsync(tenant, cancellationToken).ConfigureAwait(false);
        }

        return written;
    }

    /// <summary>
    /// Rebuilds <c>kernel.activity_entries</c> across every tenant from retained outbox history starting at
    /// <see cref="DateTimeOffset.MinValue"/>; returns how many entries were written.
    /// </summary>
    public async Task<int> RebuildAllAsync(CancellationToken cancellationToken)
    {
        var written = 0;
        foreach (var tenant in await contexts.ListTenantsAsync(cancellationToken).ConfigureAwait(false))
        {
            written += await RebuildAsync(tenant, cancellationToken).ConfigureAwait(false);
        }

        return written;
    }

    /// <summary>Projects the tenant's pending events, in batches, until none are left; returns how many were written.</summary>
    public Task<int> ProjectAsync(TenantId tenant, CancellationToken cancellationToken) =>
        RunPassAsync(tenant, rebuild: false, cancellationToken);

    /// <summary>
    /// Rebuilds the tenant's activity stream from retained outbox history starting at <see cref="DateTimeOffset.MinValue"/>,
    /// advancing its cursor across batches without rescanning earlier events; returns how many entries were written.
    /// </summary>
    public Task<int> RebuildAsync(TenantId tenant, CancellationToken cancellationToken) =>
        RunPassAsync(tenant, rebuild: true, cancellationToken);

    private async Task<int> RunPassAsync(TenantId tenant, bool rebuild, CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var lease = contexts.BindLeasedContext(db);
            DateTimeOffset since;
            if (rebuild)
            {
                since = DateTimeOffset.MinValue;
            }
            else
            {
                var highWater = await db.Set<ActivityEntryRecord>().AsNoTracking()
                    .Where(a => a.TenantId == tenant)
                    .MaxAsync(a => (DateTimeOffset?)a.Recorded, cancellationToken)
                    .ConfigureAwait(false);
                since = highWater is { } mark ? mark - options.ActivityLookBack : DateTimeOffset.MinValue;
            }

            var written = 0;
            (DateTimeOffset EnqueuedAt, Guid Id)? after = null;
            while (true)
            {
                var (batchWritten, nextAfter, fullBatch) = await ProjectBatchAsync(db, tenant, since, after, cancellationToken)
                    .ConfigureAwait(false);
                written += batchWritten;
                after = nextAfter;
                if (!fullBatch)
                {
                    return written;
                }
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    private async Task<(int Written, (DateTimeOffset EnqueuedAt, Guid Id)? NextAfter, bool FullBatch)> ProjectBatchAsync(
        KernelDbContext db,
        TenantId tenant,
        DateTimeOffset since,
        (DateTimeOffset EnqueuedAt, Guid Id)? after,
        CancellationToken cancellationToken)
    {
        var entries = db.Set<ActivityEntryRecord>();
        var outbox = db.OutboxMessages.AsNoTracking();
        IQueryable<OutboxMessageRecord> candidates;
        if (after is { } cursor)
        {
            var cursorEnqueuedAt = cursor.EnqueuedAt;
            var cursorId = cursor.Id;
            candidates = outbox.Where(o => o.TenantId == tenant
                && o.EnqueuedAt >= cursorEnqueuedAt
                && (o.EnqueuedAt > cursorEnqueuedAt || (o.EnqueuedAt == cursorEnqueuedAt && o.Id.CompareTo(cursorId) > 0)));
        }
        else
        {
            candidates = outbox.Where(o => o.TenantId == tenant && o.EnqueuedAt >= since);
        }

        var pending = await candidates
            .Where(o => !entries.Any(a => a.TenantId == tenant && a.EventId == o.EventId))
            .OrderBy(o => o.EnqueuedAt).ThenBy(o => o.Id)
            .Take(options.ActivityBatchSize)
            .Select(o => new { o.EnqueuedAt, o.Id, o.Envelope })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (pending.Count == 0)
        {
            return (0, after, false);
        }

        var nextAfter = (pending[^1].EnqueuedAt, pending[^1].Id);
        var fullBatch = pending.Count == options.ActivityBatchSize;
        var parsed = new List<(EventEnvelope Envelope, NodeRef? UnversionedSubject)>(pending.Count);
        var distinctSubjects = new List<NodeRef>(pending.Count);
        var seenSubjects = new HashSet<NodeRef>();
        foreach (var row in pending)
        {
            var envelope = JsonSerializer.Deserialize<EventEnvelope>(row.Envelope, KernelCommandPipelineJson.Options)
                ?? throw new InvalidOperationException("An outbox row holds no event envelope.");
            var unversioned = envelope.Subject?.Unversioned();
            if (unversioned is not null && seenSubjects.Add(unversioned))
            {
                distinctSubjects.Add(unversioned);
            }

            parsed.Add((envelope, unversioned));
        }

        var paths = distinctSubjects.Count == 0
            ? (IReadOnlyDictionary<NodeRef, string[]>)new Dictionary<NodeRef, string[]>()
            : await navigator.ResolveScopesAsync(tenant, distinctSubjects, cancellationToken).ConfigureAwait(false);

        var tenantScope = new[] { NodeRef.For(tenant).ToString() };
        var staged = new List<ActivityEntryRecord>(parsed.Count);
        foreach (var (envelope, unversioned) in parsed)
        {
            var subject = envelope.Subject;
            var record = new ActivityEntryRecord
            {
                TenantId = tenant,
                EventId = envelope.EventId,
                Recorded = envelope.Recorded,
                OccurredValid = envelope.OccurredValid,
                ActorId = envelope.Actor,
                Type = envelope.Type,
                Family = KernelEventFamilies.Of(envelope.Type).ToString(),
                SubjectKind = subject?.Kind,
                Subject = subject?.ToString(),
                Scope = unversioned is null ? tenantScope : paths[unversioned],
                CorrelationId = envelope.CorrelationId,
            };
            staged.Add(record);
            entries.Add(record);
        }

        try
        {
            using (db.PermitPipelineWrites())
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            db.ChangeTracker.Clear();
            return (staged.Count, nextAfter, fullBatch);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return (await ProjectIndividuallyAsync(db, tenant, staged, cancellationToken).ConfigureAwait(false), nextAfter, fullBatch);
        }
    }

    private static async Task<int> ProjectIndividuallyAsync(
        KernelDbContext db,
        TenantId tenant,
        IReadOnlyList<ActivityEntryRecord> staged,
        CancellationToken cancellationToken)
    {
        var stagedIds = staged.Select(static r => r.EventId).ToArray();
        var alreadyProjected = await db.Set<ActivityEntryRecord>().AsNoTracking()
            .Where(a => a.TenantId == tenant && stagedIds.Contains(a.EventId))
            .Select(a => a.EventId)
            .ToHashSetAsync(cancellationToken)
            .ConfigureAwait(false);

        var written = 0;
        foreach (var record in staged)
        {
            if (alreadyProjected.Contains(record.EventId))
            {
                continue;
            }

            db.Set<ActivityEntryRecord>().Add(record);
            try
            {
                using (db.PermitPipelineWrites())
                {
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                written++;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Another concurrent projector inserted this event first; idempotently skip.
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        return written;
    }
}

/// <summary>Reads <c>activity_entries</c> through a tenant-bound context (RLS), newest first.</summary>
internal sealed class KernelActivityStore(KernelTenantDbContextFactory contexts) : IActivityStore
{
    public async Task<IReadOnlyList<ActivityEntry>> QueryAsync(TenantId tenant, ActivityQuery query, int take, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var db = contexts.Create(tenant);
        var rows = db.Set<ActivityEntryRecord>().AsNoTracking().Where(a => a.TenantId == tenant);
        if (query.Scope is { } scope)
        {
            var node = scope.Unversioned().ToString();
            rows = rows.Where(a => a.Scope.Contains(node));
        }

        if (query.Families is { Count: > 0 } families)
        {
            var names = families.Select(f => f.ToString()).ToList();
            rows = rows.Where(a => names.Contains(a.Family));
        }

        if (query.ActorId is { } actorId)
        {
            rows = rows.Where(a => a.ActorId == actorId);
        }

        if (query.From is { } from)
        {
            rows = rows.Where(a => a.Recorded >= from);
        }

        if (query.To is { } to)
        {
            rows = rows.Where(a => a.Recorded <= to);
        }

        if (query.Before is { } before)
        {
            rows = rows.Where(a => a.Recorded < before.Recorded || (a.Recorded == before.Recorded && a.EventId.CompareTo(before.EventId) < 0));
        }

        var page = await rows
            .OrderByDescending(a => a.Recorded).ThenByDescending(a => a.EventId)
            .Take(take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. page.Select(a => new ActivityEntry(
            a.EventId,
            a.Type,
            Enum.Parse<EventFamily>(a.Family),
            a.Recorded,
            a.OccurredValid,
            a.ActorId,
            a.SubjectKind,
            a.Subject is null ? null : NodeRef.Parse(a.Subject),
            Masked: null,
            a.CorrelationId))];
    }
}

/// <summary>
/// Runs <see cref="KernelActivityProjector.ProjectAllAsync"/> on <see cref="KernelBackgroundOptions.ActivityInterval"/>
/// on the replica holding the <c>activity-projection</c> leader lock (ADR-2485, ADR-2601).
/// </summary>
internal sealed partial class KernelActivityProjectionService(
    IServiceScopeFactory scopes,
    IKernelLeaderLock leader,
    KernelBackgroundOptions options,
    ILogger<KernelActivityProjectionService> logger) : BackgroundService
{
    internal const string LeaderJobName = "activity-projection";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await leader.TryRunAsync(
                    LeaderJobName,
                    async ct =>
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<KernelActivityProjector>()
                            .ProjectAllAsync(ct)
                            .ConfigureAwait(false);
                    },
                    stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Host shutdown.
                break;
            }
            catch (Exception ex)
            {
                LogPassFailed(logger, ex);
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }

            await KernelOutboxRelayService.Delay(options.ActivityInterval, stoppingToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Kernel activity projection pass failed; retrying after the activity interval.")]
    private static partial void LogPassFailed(ILogger logger, Exception exception);
}

/// <summary>Registers the activity projection.</summary>
public static class KernelActivityPersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IActivityStore"/> and the projector. <paramref name="runProjector"/> also runs it as a
    /// hosted service under <see cref="IKernelLeaderLock"/>. Requires <c>AddKernelPersistence</c> and the navigator
    /// (<c>AddKernelNavigation</c>, <c>AddKernelScopeGraph</c>).
    /// </summary>
    public static IServiceCollection AddKernelActivityProjection(this IServiceCollection services, bool runProjector = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(new KernelBackgroundOptions());
        services.TryAddSingleton<KernelLeaderLock>();
        services.TryAddSingleton<IKernelLeaderLock>(sp => sp.GetRequiredService<KernelLeaderLock>());
        services.TryAddScoped<IActivityStore, KernelActivityStore>();
        services.TryAddScoped<KernelActivityProjector>();
        if (runProjector)
        {
            services.AddHostedService<KernelActivityProjectionService>();
        }

        return services;
    }
}
