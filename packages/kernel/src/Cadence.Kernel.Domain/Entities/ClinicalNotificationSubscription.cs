using System;

using Cadence.Core.Domain;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Events;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Domain.Entities;

/// <summary>
/// Governed clinical/FHIR notification subscription (CORE-FEAT-783, CORE-FEAT-746, CORE-AMB-715).
/// Intentionally separate from commercial billing <see cref="Subscription"/>: activates only when both criteria and
/// channel satisfy the effective <see cref="NotificationChannelProfile"/>, keeping disabled channels inactive with
/// zero deliveries.
/// </summary>
public sealed class ClinicalNotificationSubscription : AggregateRoot<ClinicalNotificationSubscriptionId>
{
    private ClinicalNotificationSubscription() { }

    private ClinicalNotificationSubscription(
        ClinicalNotificationSubscriptionId id,
        TenantId tenantId,
        string subscriberActorId,
        ActorKind subscriberActorKind,
        string resourceType,
        string? eventType,
        string? scopeRef,
        string? filterExpression,
        NotificationChannelKind channelKind,
        string endpoint,
        DateTimeOffset createdAt)
        : base(id)
    {
        TenantId = tenantId;
        SubscriberActorId = subscriberActorId;
        SubscriberActorKind = subscriberActorKind;
        ResourceType = resourceType;
        EventType = eventType;
        ScopeRef = scopeRef;
        FilterExpression = filterExpression;
        ChannelKind = channelKind;
        Endpoint = endpoint;
        Status = NotificationSubscriptionStatus.Inactive;
        CreatedAt = createdAt.UtcDateTime;
        CreatedBy = subscriberActorId;
    }

    /// <summary>Owning clinical tenant.</summary>
    public TenantId TenantId { get; private set; }

    /// <summary>Accountable subscriber identity whose live grants are re-evaluated on every match.</summary>
    public string SubscriberActorId { get; private set; } = string.Empty;

    /// <summary>Kind of the accountable subscriber actor.</summary>
    public ActorKind SubscriberActorKind { get; private set; }

    /// <summary>Target resource / node kind matched by this subscription.</summary>
    public string ResourceType { get; private set; } = string.Empty;

    /// <summary>Optional exact event type filter.</summary>
    public string? EventType { get; private set; }

    /// <summary>Optional canonical <see cref="NodeRef"/> string bounding the subscription scope.</summary>
    public string? ScopeRef { get; private set; }

    /// <summary>Optional profile-specific filter expression (e.g. FHIR R4 criteria).</summary>
    public string? FilterExpression { get; private set; }

    /// <summary>Delivery channel kind.</summary>
    public NotificationChannelKind ChannelKind { get; private set; }

    /// <summary>Delivery destination endpoint or channel target.</summary>
    public string Endpoint { get; private set; } = string.Empty;

    /// <summary>Current lifecycle status.</summary>
    public NotificationSubscriptionStatus Status { get; private set; }

    /// <summary>Effective profile version validated at activation, if activated.</summary>
    public string? ProfileVersion { get; private set; }

    /// <summary>UTC timestamp when the subscription was activated, or null while inactive.</summary>
    public DateTimeOffset? ActivatedAt { get; private set; }

    /// <summary>Diagnostic reason for the current status (e.g. disabled channel or unsupported criteria).</summary>
    public string? LastStatusReason { get; private set; }

    /// <summary>Reconstructs the subscriber as an <see cref="Actor"/> for live grant re-evaluation.</summary>
    public Actor SubscriberActor => new(SubscriberActorKind, SubscriberActorId);

    /// <summary>Creates a new inactive clinical notification subscription awaiting profile-validated activation.</summary>
    public static ClinicalNotificationSubscription Create(
        ClinicalNotificationSubscriptionId id,
        TenantId tenantId,
        Actor subscriber,
        NotificationSubscriptionCriteria criteria,
        NotificationChannelKind channelKind,
        string endpoint,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(subscriber);
        ArgumentNullException.ThrowIfNull(criteria);
        if (id.IsEmpty)
        {
            throw new ArgumentException("Subscription id must be non-empty.", nameof(id));
        }

        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("Tenant id must be non-empty.", nameof(tenantId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(criteria.ResourceType);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);

        return new ClinicalNotificationSubscription(
            id,
            tenantId,
            subscriber.Id,
            subscriber.Kind,
            criteria.ResourceType.Trim(),
            string.IsNullOrWhiteSpace(criteria.EventType) ? null : criteria.EventType.Trim(),
            criteria.Scope?.Unversioned().ToString(),
            string.IsNullOrWhiteSpace(criteria.FilterExpression) ? null : criteria.FilterExpression.Trim(),
            channelKind,
            endpoint.Trim(),
            now);
    }

    /// <summary>
    /// Attempts to activate this subscription against <paramref name="profile"/> (CORE-FEAT-783).
    /// When the channel is disabled or criteria are unsupported, the subscription stays <see cref="NotificationSubscriptionStatus.Inactive"/>
    /// with zero deliveries.
    /// </summary>
    public SubscriptionActivationResult Activate(NotificationChannelProfile profile, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (profile.Kind != ChannelKind)
        {
            Status = NotificationSubscriptionStatus.Inactive;
            ActivatedAt = null;
            LastStatusReason = $"Profile kind '{profile.Kind}' does not match subscription channel '{ChannelKind}'.";
            return new SubscriptionActivationResult(false, Status, "NOTIFICATION.PROFILE_MISMATCH", LastStatusReason);
        }

        if (!profile.Enabled)
        {
            Status = NotificationSubscriptionStatus.Inactive;
            ActivatedAt = null;
            LastStatusReason = $"Channel '{ChannelKind}' is disabled under profile '{profile.ProfileVersion}'.";
            return new SubscriptionActivationResult(false, Status, "NOTIFICATION.CHANNEL_DISABLED", LastStatusReason);
        }

        if (!profile.SupportedResourceTypes.Contains(ResourceType))
        {
            Status = NotificationSubscriptionStatus.Inactive;
            ActivatedAt = null;
            LastStatusReason = $"Resource type '{ResourceType}' is not supported by profile '{profile.ProfileVersion}'.";
            return new SubscriptionActivationResult(false, Status, "NOTIFICATION.UNSUPPORTED_RESOURCE", LastStatusReason);
        }

        if (EventType is not null
            && profile.SupportedEventTypes.Count > 0
            && !profile.SupportedEventTypes.Contains(EventType))
        {
            Status = NotificationSubscriptionStatus.Inactive;
            ActivatedAt = null;
            LastStatusReason = $"Event type '{EventType}' is not supported by profile '{profile.ProfileVersion}'.";
            return new SubscriptionActivationResult(false, Status, "NOTIFICATION.UNSUPPORTED_EVENT", LastStatusReason);
        }

        if (ChannelKind is NotificationChannelKind.Webhook or NotificationChannelKind.WebSocket
            && (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri)
                || (ChannelKind == NotificationChannelKind.Webhook && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                || (ChannelKind == NotificationChannelKind.WebSocket && !string.Equals(uri.Scheme, "wss", StringComparison.OrdinalIgnoreCase))))
        {
            Status = NotificationSubscriptionStatus.Inactive;
            ActivatedAt = null;
            LastStatusReason = $"Endpoint '{Endpoint}' does not satisfy TLS transport requirements for channel '{ChannelKind}'.";
            return new SubscriptionActivationResult(false, Status, "NOTIFICATION.INVALID_ENDPOINT", LastStatusReason);
        }

        Status = NotificationSubscriptionStatus.Active;
        ProfileVersion = profile.ProfileVersion;
        ActivatedAt = now;
        LastStatusReason = null;
        return new SubscriptionActivationResult(true, Status, null, null);
    }

    /// <summary>Suspends this subscription so no further events become eligible.</summary>
    public void Suspend(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Status = NotificationSubscriptionStatus.Suspended;
        LastStatusReason = reason.Trim();
    }

    /// <summary>
    /// True when this subscription is <see cref="NotificationSubscriptionStatus.Active"/> and matches the committed
    /// versioned <paramref name="envelope"/> (CORE-FEAT-746).
    /// </summary>
    public bool Matches(EventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (Status != NotificationSubscriptionStatus.Active)
        {
            return false;
        }

        if (envelope.Tenant != TenantId)
        {
            return false;
        }

        // Only committed record versions with an explicit aggregate version are eligible.
        if (envelope.Subject is not { Version: > 0 } subject)
        {
            return false;
        }

        if (!string.Equals(subject.Kind, ResourceType, StringComparison.Ordinal))
        {
            return false;
        }

        if (EventType is not null && !string.Equals(envelope.Type, EventType, StringComparison.Ordinal))
        {
            return false;
        }

        if (ScopeRef is not null
            && !string.Equals(subject.Unversioned().ToString(), ScopeRef, StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    /// <summary>Builds the deterministic logical-occurrence deduplication key for a specific committed version.</summary>
    public string BuildDeduplicationKey(NodeRef versionedSubject)
    {
        ArgumentNullException.ThrowIfNull(versionedSubject);
        if (versionedSubject.Version is not { } version)
        {
            throw new ArgumentException("A versioned NodeRef is required to build a deduplication key.", nameof(versionedSubject));
        }

        return $"{Id.Value:D}:{versionedSubject.Kind}:{versionedSubject.Id:D}@{version}";
    }
}
