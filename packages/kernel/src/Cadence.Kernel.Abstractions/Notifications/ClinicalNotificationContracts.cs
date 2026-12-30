using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Events;
using Cadence.Kernel.References;
using Cadence.Kernel.Serialization;

namespace Cadence.Kernel.Notifications;

/// <summary>Strongly-typed identifier for a clinical notification subscription (separate from commercial billing subscriptions).</summary>
[TypeConverter(typeof(ClinicalNotificationSubscriptionIdTypeConverter))]
[JsonConverter(typeof(ClinicalNotificationSubscriptionIdJsonConverter))]
public readonly record struct ClinicalNotificationSubscriptionId(Guid Value) : IEntityId<ClinicalNotificationSubscriptionId>
{
    /// <summary>Creates a new UUIDv7 clinical notification subscription identifier.</summary>
    public static ClinicalNotificationSubscriptionId New() => new(Guid.CreateVersion7());

    /// <summary>Creates a new UUIDv7 identifier stamped at <paramref name="timestamp"/>.</summary>
    public static ClinicalNotificationSubscriptionId New(DateTimeOffset timestamp) => new(Guid.CreateVersion7(timestamp));

    /// <inheritdoc />
    public static ClinicalNotificationSubscriptionId FromGuid(Guid value) => new(value);

    /// <summary>Empty sentinel identifier.</summary>
    public static ClinicalNotificationSubscriptionId Empty => new(Guid.Empty);

    /// <summary>True when this identifier is empty.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    public static explicit operator Guid(ClinicalNotificationSubscriptionId id) => id.Value;

    public static explicit operator ClinicalNotificationSubscriptionId(Guid value) => new(value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider) => Value.ToString(format, formatProvider);

    /// <inheritdoc />
    public int CompareTo(ClinicalNotificationSubscriptionId other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        ClinicalNotificationSubscriptionId other => CompareTo(other),
        _ => throw new ArgumentException($"Object must be of type {nameof(ClinicalNotificationSubscriptionId)}", nameof(obj)),
    };

    public static bool operator <(ClinicalNotificationSubscriptionId left, ClinicalNotificationSubscriptionId right) => left.CompareTo(right) < 0;
    public static bool operator <=(ClinicalNotificationSubscriptionId left, ClinicalNotificationSubscriptionId right) => left.CompareTo(right) <= 0;
    public static bool operator >(ClinicalNotificationSubscriptionId left, ClinicalNotificationSubscriptionId right) => left.CompareTo(right) > 0;
    public static bool operator >=(ClinicalNotificationSubscriptionId left, ClinicalNotificationSubscriptionId right) => left.CompareTo(right) >= 0;

    public static ClinicalNotificationSubscriptionId Parse(string s) => Parse(s, null);

    public static ClinicalNotificationSubscriptionId Parse(string s, IFormatProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new ClinicalNotificationSubscriptionId(Guid.Parse(s, provider));
    }

    public static ClinicalNotificationSubscriptionId Parse(ReadOnlySpan<char> s) => Parse(s, null);

    public static ClinicalNotificationSubscriptionId Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
        new(Guid.Parse(s, provider));

    public static bool TryParse([NotNullWhen(true)] string? s, out ClinicalNotificationSubscriptionId result) =>
        TryParse(s, null, out result);

    public static bool TryParse(ReadOnlySpan<char> s, out ClinicalNotificationSubscriptionId result) =>
        TryParse(s, null, out result);

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ClinicalNotificationSubscriptionId result)
    {
        if (Guid.TryParse(s, provider, out var guid))
        {
            result = new ClinicalNotificationSubscriptionId(guid);
            return true;
        }

        result = Empty;
        return false;
    }

    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ClinicalNotificationSubscriptionId result)
    {
        if (Guid.TryParse(s, provider, out var guid))
        {
            result = new ClinicalNotificationSubscriptionId(guid);
            return true;
        }

        result = Empty;
        return false;
    }
}

/// <summary>Type converter for <see cref="ClinicalNotificationSubscriptionId"/>.</summary>
public sealed class ClinicalNotificationSubscriptionIdTypeConverter : EntityIdTypeConverter<ClinicalNotificationSubscriptionId>;

/// <summary>JSON converter for <see cref="ClinicalNotificationSubscriptionId"/>.</summary>
public sealed class ClinicalNotificationSubscriptionIdJsonConverter : EntityIdJsonConverter<ClinicalNotificationSubscriptionId>;

/// <summary>Supported clinical notification delivery channel kinds.</summary>
public enum NotificationChannelKind
{
    /// <summary>Outbound HTTPS webhook delivery.</summary>
    Webhook,

    /// <summary>WebSocket push delivery.</summary>
    WebSocket,

    /// <summary>In-process kernel consumer handoff.</summary>
    InProcess,
}

/// <summary>Lifecycle status of a <c>ClinicalNotificationSubscription</c> (CORE-FEAT-783, CORE-FEAT-746).</summary>
public enum NotificationSubscriptionStatus
{
    /// <summary>Not active; produces zero eligible deliveries.</summary>
    Inactive,

    /// <summary>Profile-validated and active; eligible for committed-change matching.</summary>
    Active,

    /// <summary>Temporarily suspended; produces zero eligible deliveries.</summary>
    Suspended,

    /// <summary>Activation or channel validation failed; stays inactive with zero deliveries.</summary>
    Error,
}

/// <summary>Criteria describing which committed clinical record changes a subscription matches.</summary>
/// <param name="ResourceType">Target resource / node kind (e.g. <c>observation</c>, <c>collection_instance</c>, <c>enrollment</c>).</param>
/// <param name="EventType">Optional exact event type filter (null matches any committed change for <paramref name="ResourceType"/>).</param>
/// <param name="Scope">Optional parent scope node ref (e.g. a study or site) that bounds matched events.</param>
/// <param name="FilterExpression">Optional profile-specific criteria expression (e.g. FHIR R4 criteria string).</param>
public sealed record NotificationSubscriptionCriteria(
    string ResourceType,
    string? EventType = null,
    NodeRef? Scope = null,
    string? FilterExpression = null);

/// <summary>Effective deployment profile governing a clinical notification channel (CORE-FEAT-783, CORE-AMB-715).</summary>
/// <param name="Kind">Channel kind governed by this profile.</param>
/// <param name="Enabled">Whether this channel is enabled; disabled channels reject activation and stay inactive with zero deliveries.</param>
/// <param name="ProfileVersion">Effective profile version identifier (e.g. <c>fhir-r4-clinical/v1</c>).</param>
/// <param name="SupportedResourceTypes">Resource types permitted under this profile.</param>
/// <param name="SupportedEventTypes">Optional event type allowlist (empty permits all committed change events for supported resource types).</param>
/// <param name="MaxRetries">Approved retry budget for downstream dispatch (CORE-AMB-715).</param>
/// <param name="DeliveryWindow">Maximum delivery eligibility window before terminal expiry.</param>
public sealed record NotificationChannelProfile(
    NotificationChannelKind Kind,
    bool Enabled,
    string ProfileVersion,
    IReadOnlySet<string> SupportedResourceTypes,
    IReadOnlySet<string> SupportedEventTypes,
    int MaxRetries,
    TimeSpan DeliveryWindow);

/// <summary>Provides the effective notification channel profile for activation validation (CORE-FEAT-783).</summary>
public interface INotificationChannelProfileProvider
{
    /// <summary>Returns the effective profile for <paramref name="kind"/>.</summary>
    NotificationChannelProfile GetProfile(NotificationChannelKind kind);
}

/// <summary>Delivery lifecycle status for a per-recipient deferred notification (<c>WORK-FEAT-776</c>).</summary>
public enum NotificationDeliveryStatus
{
    /// <summary>Staged and awaiting its first dispatch claim.</summary>
    Pending,

    /// <summary>Claimed by a background dispatch worker with a bounded lease.</summary>
    Claimed,

    /// <summary>Successfully dispatched to the recipient channel.</summary>
    Delivered,

    /// <summary>Transient failure recorded; scheduled for exponential backoff retry.</summary>
    RetryScheduled,

    /// <summary>Exhausted configured retry allowance or hit a terminal error.</summary>
    FailedTerminal,
}

/// <summary>
/// A committed aggregate version that matched an active, currently authorized clinical notification subscription.
/// Tracks per-recipient deferred delivery state (<c>WORK-FEAT-776</c>, <c>CORE-FEAT-747</c>).
/// </summary>
public sealed record EligibleNotificationDelivery(
    Guid DeliveryId,
    TenantId TenantId,
    ClinicalNotificationSubscriptionId SubscriptionId,
    Guid EventId,
    string EventType,
    NodeRef Subject,
    long AggregateVersion,
    NotificationChannelKind ChannelKind,
    string Endpoint,
    DateTimeOffset EligibleAt,
    string DeduplicationKey,
    NotificationDeliveryStatus Status = NotificationDeliveryStatus.Pending,
    int Attempts = 0,
    int MaxAttempts = 5,
    DateTimeOffset? NextAttemptAt = null,
    string? ClaimedBy = null,
    DateTimeOffset? ClaimedUntil = null,
    DateTimeOffset? DeliveredAt = null,
    DateTimeOffset? FailedAt = null,
    string? LastError = null);

/// <summary>Result of attempting to activate a clinical notification subscription against the effective profile.</summary>
public sealed record SubscriptionActivationResult(
    bool Activated,
    NotificationSubscriptionStatus Status,
    string? FailureCode,
    string? FailureReason);

/// <summary>Store for eligible clinical notification deliveries with per-version logical deduplication.</summary>
public interface IEligibleNotificationStore
{
    /// <summary>
    /// Records <paramref name="delivery"/> if no logical occurrence with the same <see cref="EligibleNotificationDelivery.DeduplicationKey"/>
    /// already exists for <see cref="EligibleNotificationDelivery.TenantId"/>. Returns true when newly recorded, false when deduplicated.
    /// </summary>
    Task<bool> TryRecordEligibleAsync(EligibleNotificationDelivery delivery, CancellationToken cancellationToken);

    /// <summary>Lists recorded eligible deliveries for a subscription in <paramref name="tenant"/>.</summary>
    Task<IReadOnlyList<EligibleNotificationDelivery>> ListBySubscriptionAsync(
        TenantId tenant,
        ClinicalNotificationSubscriptionId subscriptionId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lists tenant-scoped per-recipient delivery outcomes for authorized operational administration (<c>WORK-FEAT-776</c>).
    /// </summary>
    Task<NotificationDeliveryPage> ListOperationalAsync(
        TenantId tenant,
        NotificationDeliveryQuery query,
        CancellationToken cancellationToken);
}

/// <summary>Evaluates committed kernel events against active clinical notification subscriptions (CORE-FEAT-746).</summary>
public interface IClinicalNotificationMatcher
{
    /// <summary>
    /// Matches a committed <paramref name="envelope"/> against active subscriptions in its tenant, re-evaluating live
    /// subscriber grants and blinding visibility before recording at most one logical eligible delivery per version.
    /// </summary>
    Task<IReadOnlyList<EligibleNotificationDelivery>> MatchCommittedEventAsync(
        EventEnvelope envelope,
        CancellationToken cancellationToken);
}
