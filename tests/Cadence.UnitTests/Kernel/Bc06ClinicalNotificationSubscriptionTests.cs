using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Activity;
using Cadence.Kernel.Application.Notifications;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.References;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// BC-06 Phase 2 verification:
/// - CORE-FEAT-783: Profile-governed clinical notification subscription activation; disabled channels remain
///   Inactive and produce zero deliveries.
/// - CORE-FEAT-746: Committed-change matching (uncommitted/unversioned events ignored), once-per-version
///   deduplication, and live subscriber grant/blinding re-evaluation via INodeVisibility.
/// </summary>
[Trait("Category", "Unit")]
public sealed class Bc06ClinicalNotificationSubscriptionTests
{
    private static readonly DateTimeOffset Now = FakeClock.DefaultStart;

    [Fact]
    public void Activate_RejectsDisabledChannel_LeavesSubscriptionInactiveWithZeroDeliveries()
    {
        var tenant = TenantId.New();
        var subscriber = Actor.Person("user:monitor-01");
        var criteria = new NotificationSubscriptionCriteria(NodeKinds.Observation, EventType: "ObservationRecorded");
        var sub = ClinicalNotificationSubscription.Create(
            ClinicalNotificationSubscriptionId.New(),
            tenant,
            subscriber,
            criteria,
            NotificationChannelKind.WebSocket,
            "wss://events.example.org/stream",
            Now);

        var profiles = new DefaultNotificationChannelProfileProvider();
        var wsProfile = profiles.GetProfile(NotificationChannelKind.WebSocket);
        wsProfile.Enabled.Should().BeFalse("WebSocket channel is disabled in the default BC-06 profile");

        var activation = sub.Activate(wsProfile, Now);

        activation.Activated.Should().BeFalse();
        activation.Status.Should().Be(NotificationSubscriptionStatus.Inactive);
        activation.FailureCode.Should().Be("NOTIFICATION.CHANNEL_DISABLED");
        sub.Status.Should().Be(NotificationSubscriptionStatus.Inactive);

        // Even a matching committed event must not match an Inactive subscription
        var committedEvent = CreateCommittedEvent(tenant, NodeRef.For(ObservationId.New(), version: 1));
        sub.Matches(committedEvent).Should().BeFalse();
    }

    [Fact]
    public void Activate_EnforcesEndpointSchemeAndProfileRules_AndActivatesValidWebhook()
    {
        var tenant = TenantId.New();
        var subscriber = Actor.Person("user:dm-01");
        var criteria = new NotificationSubscriptionCriteria(NodeKinds.Observation, EventType: "ObservationRecorded");
        var profiles = new DefaultNotificationChannelProfileProvider();
        var webhookProfile = profiles.GetProfile(NotificationChannelKind.Webhook);

        // Insecure http:// endpoint is rejected by profile
        var insecureSub = ClinicalNotificationSubscription.Create(
            ClinicalNotificationSubscriptionId.New(),
            tenant,
            subscriber,
            criteria,
            NotificationChannelKind.Webhook,
            "http://insecure.example.org/hook",
            Now);

        var insecureResult = insecureSub.Activate(webhookProfile, Now);
        insecureResult.Activated.Should().BeFalse();
        insecureResult.FailureCode.Should().Be("NOTIFICATION.INVALID_ENDPOINT");
        insecureSub.Status.Should().Be(NotificationSubscriptionStatus.Inactive);

        // Valid https:// endpoint activates cleanly
        var secureSub = ClinicalNotificationSubscription.Create(
            ClinicalNotificationSubscriptionId.New(),
            tenant,
            subscriber,
            criteria,
            NotificationChannelKind.Webhook,
            "https://hooks.example.org/clinical-events",
            Now);

        var secureResult = secureSub.Activate(webhookProfile, Now);
        secureResult.Activated.Should().BeTrue();
        secureResult.Status.Should().Be(NotificationSubscriptionStatus.Active);
        secureSub.Status.Should().Be(NotificationSubscriptionStatus.Active);
        secureSub.ProfileVersion.Should().Be(webhookProfile.ProfileVersion);
    }

    [Fact]
    public async Task Matcher_EmitsOncePerVersionForCommittedChanges_IgnoresUnversioned_AndReevaluatesLiveGrants()
    {
        var tenant = TenantId.New();
        var authorizedSubscriber = Actor.Person("user:cra-authorized");
        var blindedSubscriber = Actor.Person("user:cra-blinded");
        var clock = new FakeClock(Now);
        var profiles = new DefaultNotificationChannelProfileProvider();
        var webhookProfile = profiles.GetProfile(NotificationChannelKind.Webhook);

        var subAuthorized = ClinicalNotificationSubscription.Create(
            ClinicalNotificationSubscriptionId.New(),
            tenant,
            authorizedSubscriber,
            new NotificationSubscriptionCriteria(NodeKinds.Observation, EventType: "ObservationRecorded"),
            NotificationChannelKind.Webhook,
            "https://hooks.example.org/authorized",
            Now);
        subAuthorized.Activate(webhookProfile, Now).Activated.Should().BeTrue();

        var subBlinded = ClinicalNotificationSubscription.Create(
            ClinicalNotificationSubscriptionId.New(),
            tenant,
            blindedSubscriber,
            new NotificationSubscriptionCriteria(NodeKinds.Observation, EventType: "ObservationRecorded"),
            NotificationChannelKind.Webhook,
            "https://hooks.example.org/blinded",
            Now);
        subBlinded.Activate(webhookProfile, Now).Activated.Should().BeTrue();

        var subStore = new InMemorySubscriptionStore([subAuthorized, subBlinded]);
        var deliveryStore = new InMemoryDeliveryStore();
        var visibility = new StubNodeVisibility(blindedActors: [blindedSubscriber.Id]);
        var matcher = new ClinicalNotificationMatcher(subStore, deliveryStore, visibility, clock);

        // 1. Uncommitted / unversioned event produces 0 deliveries
        var unversioned = CreateCommittedEvent(tenant, NodeRef.For(ObservationId.New()));
        var unversionedMatches = await matcher.MatchCommittedEventAsync(unversioned, TestContext.Current.CancellationToken);
        unversionedMatches.Should().BeEmpty("unversioned/uncommitted events must never trigger deliveries");

        // 2. Committed versioned event matches authorized subscriber, excludes blinded subscriber
        var obsId = ObservationId.New();
        var subjectV1 = NodeRef.For(obsId, version: 1);
        var committedV1 = CreateCommittedEvent(tenant, subjectV1);
        var firstPass = await matcher.MatchCommittedEventAsync(committedV1, TestContext.Current.CancellationToken);

        firstPass.Should().HaveCount(1);
        firstPass[0].SubscriptionId.Should().Be(subAuthorized.Id);
        firstPass[0].AggregateVersion.Should().Be(1);
        firstPass[0].Subject.Should().Be(subjectV1);

        // 3. Replaying the same committed version is deduplicated (once per logical occurrence)
        var replayPass = await matcher.MatchCommittedEventAsync(committedV1, TestContext.Current.CancellationToken);
        replayPass.Should().BeEmpty("duplicate delivery for the same (SubscriptionId, Subject, Version) must be suppressed");

        // 4. Revoking access for authorizedSubscriber before version 2 suppresses future deliveries
        visibility.Revoke(authorizedSubscriber.Id);
        var subjectV2 = NodeRef.For(obsId, version: 2);
        var committedV2 = CreateCommittedEvent(tenant, subjectV2);
        var afterRevocation = await matcher.MatchCommittedEventAsync(committedV2, TestContext.Current.CancellationToken);
        afterRevocation.Should().BeEmpty("live grant revocation must immediately suppress subsequent matching deliveries");
    }

    private static EventEnvelope CreateCommittedEvent(TenantId tenant, NodeRef subject)
    {
        using var doc = JsonDocument.Parse("""{"status":"final"}""");
        return new EventEnvelope(
            EventId: Guid.CreateVersion7(),
            Type: "ObservationRecorded",
            SchemaVersion: 1,
            Tenant: tenant,
            OccurredValid: Now,
            Recorded: Now,
            Actor: "user:crc-01",
            ActivityId: Guid.CreateVersion7(),
            CorrelationId: Guid.CreateVersion7(),
            CausationId: null,
            Payload: doc.RootElement.Clone(),
            Subject: subject);
    }

    private sealed class InMemorySubscriptionStore(IReadOnlyList<ClinicalNotificationSubscription> subscriptions)
        : IClinicalNotificationSubscriptionStore
    {
        public Task<IReadOnlyList<ClinicalNotificationSubscription>> ListActiveAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClinicalNotificationSubscription>>(
                subscriptions.Where(s => s.TenantId == tenant && s.Status == NotificationSubscriptionStatus.Active).ToArray());

        public Task<IReadOnlyList<ClinicalNotificationSubscription>> ListBySubscriberAsync(TenantId tenant, string subscriberActorId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClinicalNotificationSubscription>>(
                subscriptions.Where(s => s.TenantId == tenant && s.SubscriberActorId == subscriberActorId).ToArray());

        public Task<ClinicalNotificationSubscription?> FindAsync(TenantId tenant, ClinicalNotificationSubscriptionId id, CancellationToken cancellationToken) =>
            Task.FromResult(subscriptions.FirstOrDefault(s => s.TenantId == tenant && s.Id == id));

        public Task SaveAsync(ClinicalNotificationSubscription subscription, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class InMemoryDeliveryStore : IEligibleNotificationStore
    {
        private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
        private readonly List<EligibleNotificationDelivery> _deliveries = [];

        public Task<bool> TryRecordEligibleAsync(EligibleNotificationDelivery delivery, CancellationToken cancellationToken)
        {
            string key = $"{delivery.TenantId.Value:D}|{delivery.SubscriptionId.Value:D}|{delivery.Subject.Kind}:{delivery.Subject.Id:D}@{delivery.AggregateVersion}";
            if (!_keys.Add(key))
            {
                return Task.FromResult(false);
            }

            _deliveries.Add(delivery);
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<EligibleNotificationDelivery>> ListBySubscriptionAsync(
            TenantId tenant,
            ClinicalNotificationSubscriptionId subscriptionId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EligibleNotificationDelivery>>(
                _deliveries
                    .Where(d => d.TenantId == tenant && d.SubscriptionId == subscriptionId)
                    .ToArray());

        public Task<NotificationDeliveryPage> ListOperationalAsync(
            TenantId tenant,
            NotificationDeliveryQuery query,
            CancellationToken cancellationToken)
        {
            var filtered = _deliveries.Where(d => d.TenantId == tenant);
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
                filtered = filtered.Where(d => string.Equals(d.EventType, query.EventType.Trim(), StringComparison.Ordinal));
            }

            var list = filtered.ToArray();
            var limit = Math.Clamp(query.Limit <= 0 ? 50 : query.Limit, 1, 200);
            var offset = Math.Max(query.Offset, 0);
            return Task.FromResult(new NotificationDeliveryPage(
                list.Skip(offset).Take(limit).ToArray(),
                list.Length,
                limit,
                offset));
        }
    }

    private sealed class StubNodeVisibility(IEnumerable<string> blindedActors) : INodeVisibility
    {
        private readonly HashSet<string> _maskedActors = new(blindedActors, StringComparer.Ordinal);

        public void Revoke(string actorId) => _maskedActors.Add(actorId);

        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken)
        {
            if (!_maskedActors.Contains(reader.Id))
            {
                return ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
            }

            var masked = nodes.ToDictionary(static n => n, static _ => MaskReason.Blinded);
            return ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(masked);
        }
    }
}
