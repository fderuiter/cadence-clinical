using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Notifications;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.Persistence.Configurations;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Npgsql;

namespace Cadence.Kernel.Persistence.Notifications;

/// <summary>Persisted eligible notification delivery row tracking per-recipient deferred delivery state (<c>WORK-FEAT-776</c>).</summary>
internal sealed class EligibleNotificationDeliveryRecord
{
    public Guid DeliveryId { get; init; }
    public TenantId TenantId { get; init; }
    public ClinicalNotificationSubscriptionId SubscriptionId { get; init; }
    public Guid EventId { get; init; }
    public string EventType { get; init; } = string.Empty;
    public string SubjectRef { get; init; } = string.Empty;
    public long AggregateVersion { get; init; }
    public NotificationChannelKind ChannelKind { get; init; }
    public string Endpoint { get; init; } = string.Empty;
    public DateTimeOffset EligibleAt { get; init; }
    public string DeduplicationKey { get; init; } = string.Empty;
    public NotificationDeliveryStatus Status { get; set; } = NotificationDeliveryStatus.Pending;
    public int Attempts { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string? ClaimedBy { get; set; }
    public DateTimeOffset? ClaimedUntil { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public DateTimeOffset? FailedAt { get; set; }
    public string? LastError { get; set; }
}

internal sealed class ClinicalNotificationSubscriptionConfiguration : IEntityTypeConfiguration<ClinicalNotificationSubscription>
{
    public void Configure(EntityTypeBuilder<ClinicalNotificationSubscription> builder)
    {
        builder.ToTable("clinical_notification_subscriptions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SubscriberActorId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.SubscriberActorKind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.ResourceType).HasMaxLength(64).IsRequired();
        builder.Property(x => x.EventType).HasMaxLength(200);
        builder.Property(x => x.ScopeRef).HasMaxLength(256);
        builder.Property(x => x.FilterExpression).HasMaxLength(1000);
        builder.Property(x => x.ChannelKind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Endpoint).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.ProfileVersion).HasMaxLength(64);
        builder.Property(x => x.LastStatusReason).HasMaxLength(1000);
        builder.Ignore(x => x.SubscriberActor);
        builder.HasIndex(x => new { x.TenantId, x.Status });
        builder.HasIndex(x => new { x.TenantId, x.SubscriberActorId });
        AuditColumns.Configure(builder);
    }
}

internal sealed class EligibleNotificationDeliveryConfiguration : IEntityTypeConfiguration<EligibleNotificationDeliveryRecord>
{
    public void Configure(EntityTypeBuilder<EligibleNotificationDeliveryRecord> builder)
    {
        builder.ToTable("eligible_notification_deliveries");
        builder.HasKey(x => x.DeliveryId);
        builder.Property(x => x.EventType).HasMaxLength(200).IsRequired();
        builder.Property(x => x.SubjectRef).HasMaxLength(256).IsRequired();
        builder.Property(x => x.ChannelKind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Endpoint).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.DeduplicationKey).HasMaxLength(320).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired().HasDefaultValue(NotificationDeliveryStatus.Pending);
        builder.Property(x => x.MaxAttempts).HasDefaultValue(5);
        builder.Property(x => x.ClaimedBy).HasMaxLength(256);
        builder.Property(x => x.LastError).HasMaxLength(2000);
        builder.HasIndex(x => new { x.TenantId, x.DeduplicationKey }).IsUnique();
        builder.HasIndex(x => new { x.TenantId, x.SubscriptionId, x.EligibleAt });
        builder.HasIndex(x => new { x.TenantId, x.Status, x.NextAttemptAt });
    }
}

internal sealed class KernelClinicalNotificationSubscriptionStore(
    KernelTenantDbContextFactory contexts) : IClinicalNotificationSubscriptionStore
{
    public async Task<IReadOnlyList<ClinicalNotificationSubscription>> ListActiveAsync(
        TenantId tenant,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await db.ClinicalNotificationSubscriptions.AsNoTracking()
            .Where(s => s.TenantId == tenant && s.Status == NotificationSubscriptionStatus.Active)
            .OrderBy(s => s.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ClinicalNotificationSubscription>> ListBySubscriberAsync(
        TenantId tenant,
        string subscriberActorId,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await db.ClinicalNotificationSubscriptions.AsNoTracking()
            .Where(s => s.TenantId == tenant && s.SubscriberActorId == subscriberActorId)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ClinicalNotificationSubscription?> FindAsync(
        TenantId tenant,
        ClinicalNotificationSubscriptionId id,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await db.ClinicalNotificationSubscriptions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.TenantId == tenant && s.Id == id, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task SaveAsync(ClinicalNotificationSubscription subscription, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        await using var db = contexts.Create(subscription.TenantId);
        using var writes = db.PermitPipelineWrites();

        var exists = await db.ClinicalNotificationSubscriptions.AsNoTracking()
            .AnyAsync(s => s.Id == subscription.Id, cancellationToken)
            .ConfigureAwait(false);
        if (exists)
        {
            db.ClinicalNotificationSubscriptions.Update(subscription);
        }
        else
        {
            db.ClinicalNotificationSubscriptions.Add(subscription);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class KernelEligibleNotificationStore(
    KernelTenantDbContextFactory contexts) : IEligibleNotificationStore
{
    public async Task<bool> TryRecordEligibleAsync(
        EligibleNotificationDelivery delivery,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        await using var db = contexts.Create(delivery.TenantId);
        using var writes = db.PermitPipelineWrites();

        var exists = await db.EligibleNotificationDeliveries.AsNoTracking()
            .AnyAsync(
                d => d.TenantId == delivery.TenantId && d.DeduplicationKey == delivery.DeduplicationKey,
                cancellationToken)
            .ConfigureAwait(false);
        if (exists)
        {
            return false;
        }

        db.EligibleNotificationDeliveries.Add(new EligibleNotificationDeliveryRecord
        {
            DeliveryId = delivery.DeliveryId,
            TenantId = delivery.TenantId,
            SubscriptionId = delivery.SubscriptionId,
            EventId = delivery.EventId,
            EventType = delivery.EventType,
            SubjectRef = delivery.Subject.ToString(),
            AggregateVersion = delivery.AggregateVersion,
            ChannelKind = delivery.ChannelKind,
            Endpoint = delivery.Endpoint,
            EligibleAt = delivery.EligibleAt,
            DeduplicationKey = delivery.DeduplicationKey,
            Status = delivery.Status,
            Attempts = delivery.Attempts,
            MaxAttempts = delivery.MaxAttempts > 0 ? delivery.MaxAttempts : 5,
            NextAttemptAt = delivery.NextAttemptAt,
            ClaimedBy = delivery.ClaimedBy,
            ClaimedUntil = delivery.ClaimedUntil,
            DeliveredAt = delivery.DeliveredAt,
            FailedAt = delivery.FailedAt,
            LastError = delivery.LastError,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<EligibleNotificationDelivery>> ListBySubscriptionAsync(
        TenantId tenant,
        ClinicalNotificationSubscriptionId subscriptionId,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var rows = await db.EligibleNotificationDeliveries.AsNoTracking()
            .Where(d => d.TenantId == tenant && d.SubscriptionId == subscriptionId)
            .OrderBy(d => d.EligibleAt)
            .ThenBy(d => d.DeliveryId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. rows.Select(ToModel)];
    }

    public async Task<NotificationDeliveryPage> ListOperationalAsync(
        TenantId tenant,
        NotificationDeliveryQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = Math.Clamp(query.Limit <= 0 ? 50 : query.Limit, 1, 200);
        var offset = Math.Max(query.Offset, 0);

        await using var db = contexts.Create(tenant);
        IQueryable<EligibleNotificationDeliveryRecord> filtered = db.EligibleNotificationDeliveries
            .AsNoTracking()
            .Where(d => d.TenantId == tenant);

        if (query.Status is { } status)
        {
            filtered = filtered.Where(d => d.Status == status);
        }

        if (query.ChannelKind is { } channelKind)
        {
            filtered = filtered.Where(d => d.ChannelKind == channelKind);
        }

        if (!string.IsNullOrWhiteSpace(query.EventType))
        {
            var eventType = query.EventType.Trim();
            filtered = filtered.Where(d => d.EventType == eventType);
        }

        var totalCount = await filtered.CountAsync(cancellationToken).ConfigureAwait(false);
        var rows = await filtered
            .OrderByDescending(d => d.EligibleAt)
            .ThenByDescending(d => d.DeliveryId)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new NotificationDeliveryPage(
            [.. rows.Select(ToModel)],
            totalCount,
            limit,
            offset);
    }

    internal static EligibleNotificationDelivery ToModel(EligibleNotificationDeliveryRecord d) =>
        new(
            d.DeliveryId,
            d.TenantId,
            d.SubscriptionId,
            d.EventId,
            d.EventType,
            NodeRef.Parse(d.SubjectRef),
            d.AggregateVersion,
            d.ChannelKind,
            d.Endpoint,
            d.EligibleAt,
            d.DeduplicationKey,
            d.Status,
            d.Attempts,
            d.MaxAttempts,
            d.NextAttemptAt,
            d.ClaimedBy,
            d.ClaimedUntil,
            d.DeliveredAt,
            d.FailedAt,
            d.LastError);
}
