using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Notifications;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Governed clinical notification subscription endpoints (<c>/api/v1/kernel/notifications/subscriptions</c>) enforcing
/// profile-validated activation (<c>CORE-FEAT-783</c>) and authorized inspection of eligible deliveries (<c>CORE-FEAT-746</c>).
/// </summary>
internal static class KernelNotificationSubscriptionEndpoints
{
    internal static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/notifications/subscriptions", CreateAndActivateAsync)
            .WithName("KernelCreateClinicalNotificationSubscription")
            .WithSummary("Creates and activates a clinical notification subscription against the effective channel profile.")
            .Produces<KernelClinicalNotificationSubscriptionResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesKernelErrors(
                KernelErrors.ActorUnresolved,
                KernelErrors.CommandInvalid,
                KernelErrors.AuthorizationDenied,
                KernelErrors.ReferencedResourceNotFound);

        group.MapGet("/notifications/subscriptions", ListMineAsync)
            .WithName("KernelListClinicalNotificationSubscriptions")
            .WithSummary("Lists clinical notification subscriptions owned by the current caller.")
            .Produces<IReadOnlyList<KernelClinicalNotificationSubscriptionResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/notifications/subscriptions/{subscriptionId:guid}/eligible-deliveries", ListEligibleDeliveriesAsync)
            .WithName("KernelListEligibleNotificationDeliveries")
            .WithSummary("Lists committed event versions eligible for delivery on a subscription owned by the caller.")
            .Produces<IReadOnlyList<KernelEligibleNotificationDeliveryResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    internal static async Task<Results<Created<KernelClinicalNotificationSubscriptionResponse>, ProblemHttpResult>> CreateAndActivateAsync(
        [FromBody] CreateClinicalNotificationSubscriptionRequest request,
        HttpContext context,
        IKernelNavigator navigator,
        INodeVisibility visibility,
        ICurrentActor currentActor,
        INotificationChannelProfileProvider profileProvider,
        IClinicalNotificationSubscriptionStore store,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is not { } actor)
        {
            return TypedResults.Problem(
                title: "No accountable subscriber",
                detail: "Clinical notification subscriptions require an authenticated accountable principal.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrWhiteSpace(request.ResourceType) || string.IsNullOrWhiteSpace(request.Endpoint))
        {
            return KernelProblems.BadRequest("Invalid subscription", "ResourceType and Endpoint are required.");
        }

        if (!Enum.TryParse<NotificationChannelKind>(request.ChannelKind, ignoreCase: true, out var channelKind)
            || !Enum.IsDefined(channelKind))
        {
            return KernelProblems.BadRequest(
                "Invalid channel",
                $"'{request.ChannelKind}' is not a supported channel kind: expected Webhook, WebSocket, or InProcess.");
        }

        var tenant = KernelRequestTenant.Get(context);
        NodeRef? scopeRef = null;
        NodeRef gate = NodeRef.For(tenant);
        if (!string.IsNullOrWhiteSpace(request.Scope))
        {
            if (KernelStudyLookup.ValidateScopeOrStudyCodeSyntax(request.Scope) is { } invalidScope)
            {
                return invalidScope;
            }

            var (resolvedScope, scopeProblem) = await KernelStudyLookup
                .ResolveScopeOrStudyCodeAsync(tenant, request.Scope, context, navigator, cancellationToken)
                .ConfigureAwait(false);
            if (scopeProblem is not null)
            {
                return scopeProblem;
            }

            scopeRef = resolvedScope.ScopeRef;
            gate = resolvedScope.PinnedRef;
        }

        var masks = await KernelReadMasking
            .MaskAsync(visibility, currentActor, tenant, [gate, gate.Unversioned()], cancellationToken)
            .ConfigureAwait(false);
        if ((masks.For(gate) ?? masks.For(gate.Unversioned())) is not null)
        {
            return KernelProblems.NotVisible("You lack current authority for the requested subscription scope.");
        }

        var now = KernelTimestamps.ToStoredPrecision(clock.UtcNow);
        var criteria = new NotificationSubscriptionCriteria(
            request.ResourceType.Trim(),
            request.EventType,
            scopeRef,
            request.FilterExpression);
        var subscription = ClinicalNotificationSubscription.Create(
            ClinicalNotificationSubscriptionId.New(now),
            tenant,
            actor,
            criteria,
            channelKind,
            request.Endpoint,
            now);

        var profile = profileProvider.GetProfile(channelKind);
        var activation = subscription.Activate(profile, now);
        await store.SaveAsync(subscription, cancellationToken).ConfigureAwait(false);

        if (!activation.Activated)
        {
            return TypedResults.Problem(
                title: activation.FailureCode ?? "NOTIFICATION.ACTIVATION_REJECTED",
                detail: activation.FailureReason ?? "Subscription does not satisfy the effective profile and remains inactive.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var response = KernelClinicalNotificationSubscriptionResponse.From(subscription);
        return TypedResults.Created($"/api/v1/kernel/notifications/subscriptions/{subscription.Id}", response);
    }

    internal static async Task<Results<Ok<IReadOnlyList<KernelClinicalNotificationSubscriptionResponse>>, ProblemHttpResult>> ListMineAsync(
        HttpContext context,
        ICurrentActor currentActor,
        IClinicalNotificationSubscriptionStore store,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is not { } actor)
        {
            return TypedResults.Problem(
                title: "No accountable caller",
                detail: "Listing subscriptions requires an authenticated accountable principal.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var tenant = KernelRequestTenant.Get(context);
        var items = await store.ListBySubscriberAsync(tenant, actor.Id, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok<IReadOnlyList<KernelClinicalNotificationSubscriptionResponse>>(
            [.. items.Select(KernelClinicalNotificationSubscriptionResponse.From)]);
    }

    internal static async Task<Results<Ok<IReadOnlyList<KernelEligibleNotificationDeliveryResponse>>, ProblemHttpResult>> ListEligibleDeliveriesAsync(
        Guid subscriptionId,
        HttpContext context,
        ICurrentActor currentActor,
        IClinicalNotificationSubscriptionStore subscriptions,
        IEligibleNotificationStore eligibleStore,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is not { } actor)
        {
            return TypedResults.Problem(
                title: "No accountable caller",
                detail: "Reading eligible deliveries requires an authenticated accountable principal.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var tenant = KernelRequestTenant.Get(context);
        var id = ClinicalNotificationSubscriptionId.FromGuid(subscriptionId);
        var subscription = await subscriptions.FindAsync(tenant, id, cancellationToken).ConfigureAwait(false);
        if (subscription is null || !string.Equals(subscription.SubscriberActorId, actor.Id, StringComparison.Ordinal))
        {
            return KernelProblems.NotVisible("The requested clinical notification subscription is not visible under your current authority.");
        }

        var deliveries = await eligibleStore.ListBySubscriptionAsync(tenant, id, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok<IReadOnlyList<KernelEligibleNotificationDeliveryResponse>>(
            [.. deliveries.Select(KernelEligibleNotificationDeliveryResponse.From)]);
    }
}

/// <summary>Request payload to create and activate a clinical notification subscription.</summary>
public sealed record CreateClinicalNotificationSubscriptionRequest(
    string ResourceType,
    string ChannelKind,
    string Endpoint,
    string? EventType = null,
    string? Scope = null,
    string? FilterExpression = null);

/// <summary>Response representation of a clinical notification subscription.</summary>
public sealed record KernelClinicalNotificationSubscriptionResponse(
    Guid Id,
    string SubscriberActorId,
    string ResourceType,
    string? EventType,
    string? Scope,
    string ChannelKind,
    string Endpoint,
    string Status,
    string? ProfileVersion,
    DateTimeOffset? ActivatedAt,
    string? LastStatusReason)
{
    internal static KernelClinicalNotificationSubscriptionResponse From(ClinicalNotificationSubscription sub) =>
        new(
            sub.Id.Value,
            sub.SubscriberActorId,
            sub.ResourceType,
            sub.EventType,
            sub.ScopeRef,
            sub.ChannelKind.ToString(),
            sub.Endpoint,
            sub.Status.ToString(),
            sub.ProfileVersion,
            sub.ActivatedAt,
            sub.LastStatusReason);
}

/// <summary>Response representation of an eligible committed-change notification delivery and its per-recipient outcome.</summary>
public sealed record KernelEligibleNotificationDeliveryResponse(
    Guid DeliveryId,
    Guid SubscriptionId,
    Guid EventId,
    string EventType,
    string SubjectRef,
    long AggregateVersion,
    string ChannelKind,
    string Endpoint,
    DateTimeOffset EligibleAt,
    string DeduplicationKey,
    string Status,
    int Attempts,
    int MaxAttempts,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? FailedAt,
    string? LastError)
{
    internal static KernelEligibleNotificationDeliveryResponse From(EligibleNotificationDelivery d) =>
        new(
            d.DeliveryId,
            d.SubscriptionId.Value,
            d.EventId,
            d.EventType,
            d.Subject.ToString(),
            d.AggregateVersion,
            d.ChannelKind.ToString(),
            d.Endpoint,
            d.EligibleAt,
            d.DeduplicationKey,
            d.Status.ToString(),
            d.Attempts,
            d.MaxAttempts,
            d.NextAttemptAt,
            d.DeliveredAt,
            d.FailedAt,
            d.LastError);
}
