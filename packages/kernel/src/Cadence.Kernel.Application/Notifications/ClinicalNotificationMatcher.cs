using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Notifications;

/// <summary>Persistence port for governed <see cref="ClinicalNotificationSubscription"/> aggregates.</summary>
public interface IClinicalNotificationSubscriptionStore
{
    /// <summary>Lists all active subscriptions for <paramref name="tenant"/>.</summary>
    Task<IReadOnlyList<ClinicalNotificationSubscription>> ListActiveAsync(
        TenantId tenant,
        CancellationToken cancellationToken);

    /// <summary>Lists all subscriptions owned by <paramref name="subscriberActorId"/> in <paramref name="tenant"/>.</summary>
    Task<IReadOnlyList<ClinicalNotificationSubscription>> ListBySubscriberAsync(
        TenantId tenant,
        string subscriberActorId,
        CancellationToken cancellationToken);

    /// <summary>Finds a subscription by id within <paramref name="tenant"/>.</summary>
    Task<ClinicalNotificationSubscription?> FindAsync(
        TenantId tenant,
        ClinicalNotificationSubscriptionId id,
        CancellationToken cancellationToken);

    /// <summary>Persists a new or updated clinical notification subscription.</summary>
    Task SaveAsync(ClinicalNotificationSubscription subscription, CancellationToken cancellationToken);
}

/// <summary>
/// Effective clinical notification channel profiles (CORE-FEAT-783, CORE-AMB-715).
/// Supports deployment-level enable/disable toggles per channel kind.
/// </summary>
public sealed class DefaultNotificationChannelProfileProvider : INotificationChannelProfileProvider
{
    /// <summary>Default profile version identifier.</summary>
    public const string DefaultProfileVersion = "fhir-r4-clinical/v1";

    private static readonly HashSet<string> DefaultResourceTypes = new(StringComparer.Ordinal)
    {
        NodeKinds.Observation,
        NodeKinds.CollectionInstance,
        NodeKinds.Enrollment,
        NodeKinds.Participant,
        NodeKinds.Study,
        NodeKinds.StudySite,
        NodeKinds.ProtocolVersion,
        NodeKinds.Assertion,
        NodeKinds.Attestation,
        NodeKinds.Proposal,
    };

    private readonly IReadOnlyDictionary<NotificationChannelKind, NotificationChannelProfile> _profiles;

    /// <summary>Initializes the default clinical notification profiles.</summary>
    public DefaultNotificationChannelProfileProvider(
        IReadOnlyDictionary<NotificationChannelKind, NotificationChannelProfile>? profiles = null)
    {
        _profiles = profiles ?? CreateDefaults();
    }

    /// <inheritdoc />
    public NotificationChannelProfile GetProfile(NotificationChannelKind kind) =>
        _profiles.TryGetValue(kind, out var profile)
            ? profile
            : new NotificationChannelProfile(
                kind,
                Enabled: false,
                DefaultProfileVersion,
                DefaultResourceTypes,
                new HashSet<string>(StringComparer.Ordinal),
                MaxRetries: 0,
                DeliveryWindow: TimeSpan.Zero);

    private static Dictionary<NotificationChannelKind, NotificationChannelProfile> CreateDefaults() =>
        new()
        {
            [NotificationChannelKind.Webhook] = new NotificationChannelProfile(
                NotificationChannelKind.Webhook,
                Enabled: true,
                DefaultProfileVersion,
                DefaultResourceTypes,
                new HashSet<string>(StringComparer.Ordinal),
                MaxRetries: 5,
                DeliveryWindow: TimeSpan.FromHours(24)),
            [NotificationChannelKind.InProcess] = new NotificationChannelProfile(
                NotificationChannelKind.InProcess,
                Enabled: true,
                DefaultProfileVersion,
                DefaultResourceTypes,
                new HashSet<string>(StringComparer.Ordinal),
                MaxRetries: 5,
                DeliveryWindow: TimeSpan.FromHours(24)),
            [NotificationChannelKind.WebSocket] = new NotificationChannelProfile(
                NotificationChannelKind.WebSocket,
                Enabled: false,
                DefaultProfileVersion,
                DefaultResourceTypes,
                new HashSet<string>(StringComparer.Ordinal),
                MaxRetries: 3,
                DeliveryWindow: TimeSpan.FromMinutes(15)),
        };
}

/// <summary>
/// Evaluates committed outbox events against active <see cref="ClinicalNotificationSubscription"/>s (CORE-FEAT-746,
/// CORE-AMB-715):
/// <list type="bullet">
/// <item>Only committed events with an explicit aggregate version are matched (rolled-back writes never reach the outbox).</item>
/// <item>Re-evaluates the subscriber's LIVE current tenant, study, site, patient, and blinding grants via <see cref="INodeVisibility"/> before marking eligible.</item>
/// <item>Deduplicates logical occurrences per <c>(SubscriptionId, Subject, AggregateVersion)</c> so each committed version becomes eligible at most once.</item>
/// </list>
/// </summary>
public sealed class ClinicalNotificationMatcher(
    IClinicalNotificationSubscriptionStore subscriptions,
    IEligibleNotificationStore eligibleStore,
    INodeVisibility visibility,
    IClock clock) : IClinicalNotificationMatcher
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<EligibleNotificationDelivery>> MatchCommittedEventAsync(
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Subject is not { Version: { } version } subject || version <= 0)
        {
            return [];
        }

        var activeSubscriptions = await subscriptions
            .ListActiveAsync(envelope.Tenant, cancellationToken)
            .ConfigureAwait(false);
        if (activeSubscriptions.Count == 0)
        {
            return [];
        }

        var now = KernelTimestamps.ToStoredPrecision(clock.UtcNow);
        var recorded = new List<EligibleNotificationDelivery>();

        foreach (var subscription in activeSubscriptions)
        {
            if (!subscription.Matches(envelope))
            {
                continue;
            }

            // Re-evaluate the subscriber's LIVE current grants and blinding visibility before marking eligible.
            var masks = await visibility
                .MaskAsync(envelope.Tenant, subscription.SubscriberActor, [subject, subject.Unversioned()], cancellationToken)
                .ConfigureAwait(false);
            if (masks.ContainsKey(subject) || masks.ContainsKey(subject.Unversioned()))
            {
                continue;
            }

            var deduplicationKey = subscription.BuildDeduplicationKey(subject);
            var delivery = new EligibleNotificationDelivery(
                Guid.CreateVersion7(now),
                envelope.Tenant,
                subscription.Id,
                envelope.EventId,
                envelope.Type,
                subject,
                version,
                subscription.ChannelKind,
                subscription.Endpoint,
                now,
                deduplicationKey);

            if (await eligibleStore.TryRecordEligibleAsync(delivery, cancellationToken).ConfigureAwait(false))
            {
                recorded.Add(delivery);
            }
        }

        return recorded;
    }
}
