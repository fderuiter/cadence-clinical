using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Diagnostics;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cadence.Kernel.Persistence.Outbox;

/// <summary>
/// Tenant-RLS-scoped operational service for inspecting quarantined outbox events and atomically returning them to
/// pending so the outbox relay resumes the blocked aggregate stream (<c>WORK-FEAT-777</c>).
/// </summary>
internal sealed partial class KernelOutboxQuarantineService(
    KernelTenantDbContextFactory contextFactory,
    IClock clock,
    ILogger<KernelOutboxQuarantineService> logger) : IOutboxQuarantineService
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 200;

    /// <inheritdoc />
    public async Task<OutboxQuarantinePage> ListAsync(
        TenantId tenant,
        OutboxQuarantineQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = Math.Clamp(query.Limit <= 0 ? DefaultLimit : query.Limit, 1, MaxLimit);
        var offset = Math.Max(query.Offset, 0);

        await using var db = contextFactory.Create(tenant);
        IQueryable<OutboxQuarantineMessageRecord> filtered = db.OutboxQuarantineMessages
            .AsNoTracking()
            .Where(q => q.TenantId == tenant);

        if (!query.IncludeRequeued)
        {
            filtered = filtered.Where(q => q.RequeuedAt == null);
        }

        if (!string.IsNullOrWhiteSpace(query.StreamKey))
        {
            var streamKey = query.StreamKey.Trim();
            filtered = filtered.Where(q => q.StreamKey == streamKey);
        }

        if (!string.IsNullOrWhiteSpace(query.EventType))
        {
            var eventType = query.EventType.Trim();
            filtered = filtered.Where(q => q.Type == eventType);
        }

        var totalCount = await filtered.CountAsync(cancellationToken).ConfigureAwait(false);
        var rows = await filtered
            .OrderByDescending(q => q.QuarantinedAt)
            .ThenByDescending(q => q.Id)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new OutboxQuarantinePage(
            [.. rows.Select(ToItem)],
            totalCount,
            limit,
            offset);
    }

    /// <inheritdoc />
    public async Task<OutboxRequeueResult> RequeueAsync(
        TenantId tenant,
        Guid quarantineId,
        string actorId,
        string reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(actorId))
        {
            throw new ArgumentException("An accountable operator actor identifier is required.", nameof(actorId));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("A non-empty audit reason is required to requeue a quarantined outbox event.", nameof(reason));
        }

        var trimmedActor = actorId.Trim();
        var trimmedReason = reason.Trim();
        var now = KernelTimestamps.ToStoredPrecision(clock.UtcNow);

        using var activity = KernelTelemetryDiagnostics.ActivitySource.StartActivity(
            "kernel.outbox.quarantine.requeue",
            ActivityKind.Internal);
        activity?.SetTag("cadence.tenant_id", tenant.ToString());
        activity?.SetTag("cadence.outbox.quarantine_id", quarantineId.ToString("D"));

        await using var db = contextFactory.Create(tenant);
        using var writes = db.PermitPipelineWrites();
#pragma warning disable RS0030 // Kernel contexts register no retrying execution strategy (KernelDatabase.UseKernelNpgsql).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
#pragma warning restore RS0030

        var lockedRows = await db.OutboxQuarantineMessages
            .FromSql(
                $"""
                SELECT q.* FROM kernel.outbox_quarantine_messages q
                WHERE q.tenant_id = {tenant.Value}
                  AND q.id = {quarantineId}
                FOR UPDATE OF q SKIP LOCKED
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var quarantine = lockedRows.SingleOrDefault();
        if (quarantine is null)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            var exists = await db.OutboxQuarantineMessages.AsNoTracking()
                .AnyAsync(q => q.TenantId == tenant && q.Id == quarantineId, cancellationToken)
                .ConfigureAwait(false);
            return exists
                ? new OutboxRequeueResult(
                    OutboxRequeueStatus.Conflict,
                    ConflictDetail: "The quarantined outbox event is currently locked by a competing requeue operation.")
                : new OutboxRequeueResult(OutboxRequeueStatus.NotFound);
        }

        if (quarantine.RequeuedAt is not null)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new OutboxRequeueResult(
                OutboxRequeueStatus.Conflict,
                ToItem(quarantine),
                "The quarantined outbox event has already been requeued.");
        }

        var outboxRows = await db.OutboxMessages
            .FromSql(
                $"""
                SELECT o.* FROM kernel.outbox_messages o
                WHERE o.tenant_id = {tenant.Value}
                  AND o.id = {quarantine.OutboxMessageId}
                FOR UPDATE OF o SKIP LOCKED
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var outbox = outboxRows.SingleOrDefault();
        if (outbox is null || outbox.DispatchedAt is not null || outbox.QuarantinedAt is null)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new OutboxRequeueResult(
                OutboxRequeueStatus.Conflict,
                ToItem(quarantine),
                "The underlying outbox message is already pending, dispatched, or locked by a competing worker.");
        }

        quarantine.RequeuedAt = now;
        quarantine.RequeuedBy = trimmedActor;
        quarantine.RequeueReason = trimmedReason;

        outbox.QuarantinedAt = null;
        outbox.Attempts = 0;
        outbox.NextAttemptAt = now;
        outbox.LastError = null;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        LogQuarantinedEventRequeued(
            logger,
            quarantine.Id,
            quarantine.EventId,
            quarantine.StreamKey,
            trimmedActor);

        return new OutboxRequeueResult(OutboxRequeueStatus.Requeued, ToItem(quarantine));
    }

    private static OutboxQuarantineItem ToItem(OutboxQuarantineMessageRecord record) =>
        new(
            record.Id,
            record.OutboxMessageId,
            record.EventId,
            record.TenantId,
            record.StreamKey,
            record.Type,
            record.Attempts,
            record.Reason,
            record.LastError,
            record.EnqueuedAt,
            record.QuarantinedAt,
            record.RequeuedAt,
            record.RequeuedBy,
            record.RequeueReason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Requeued quarantined outbox record {QuarantineId} (event {EventId}, stream {StreamKey}) by operator {ActorId}.")]
    private static partial void LogQuarantinedEventRequeued(
        ILogger logger,
        Guid quarantineId,
        Guid eventId,
        string streamKey,
        string actorId);
}
