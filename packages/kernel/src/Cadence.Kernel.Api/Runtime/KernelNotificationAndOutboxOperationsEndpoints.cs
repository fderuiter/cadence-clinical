using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api.Runtime;

/// <summary>
/// Authorized operational endpoints for per-recipient deferred notification delivery tracking (<c>WORK-FEAT-776</c>)
/// and outbox quarantine inspection / atomic manual requeue (<c>WORK-FEAT-777</c>).
/// </summary>
internal static class KernelNotificationAndOutboxOperationsEndpoints
{
    private const string OperationsManageCapability = "core.operations.manage";

    internal static void MapNotificationAndOutboxOperations(this RouteGroupBuilder group)
    {
        group.MapGet("/notifications/deliveries", ListNotificationDeliveriesAsync)
            .WithName("KernelListOperationalNotificationDeliveries")
            .WithSummary("Lists tenant-scoped per-recipient deferred notification delivery outcomes for authorized operators.")
            .Produces<KernelOperationalNotificationDeliveriesResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/outbox/quarantine", ListQuarantinedOutboxAsync)
            .WithName("KernelListQuarantinedOutboxMessages")
            .WithSummary("Lists tenant-scoped quarantined outbox messages holding back aggregate streams.")
            .Produces<KernelOutboxQuarantineResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/outbox/quarantine/{quarantineId:guid}/requeue", RequeueQuarantinedOutboxAsync)
            .WithName("KernelRequeueQuarantinedOutboxMessage")
            .WithSummary("Atomically returns a quarantined outbox message to pending with audit attribution.")
            .Produces<KernelOutboxRequeueResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesKernelErrors(
                KernelErrors.ActorUnresolved,
                KernelErrors.AuthorizationDenied,
                KernelErrors.NotFound,
                KernelErrors.ConcurrencyConflict,
                KernelErrors.CommandInvalid);
    }

    private static async Task<IResult> ListNotificationDeliveriesAsync(
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        IEligibleNotificationStore eligibleStore,
        string? status,
        string? channelKind,
        string? eventType,
        int? limit,
        int? offset,
        CancellationToken cancellationToken)
    {
        (IResult? denied, TenantId tenantId) = await KernelRuntimeOperationsEndpoints.AuthorizeOperatorAsync(
            httpContext,
            currentActor,
            authorityStore,
            clock,
            cancellationToken,
            requiredCapability: OperationsManageCapability,
            requirePlatformOperatorRole: true).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        NotificationDeliveryStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<NotificationDeliveryStatus>(status.Trim(), ignoreCase: true, out var s)
                || !Enum.IsDefined(s))
            {
                return Results.Problem(
                    title: "Bad Request",
                    detail: $"Invalid delivery status filter '{status}'. Expected Pending, Claimed, Delivered, RetryScheduled, or FailedTerminal.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            parsedStatus = s;
        }

        NotificationChannelKind? parsedChannel = null;
        if (!string.IsNullOrWhiteSpace(channelKind))
        {
            if (!Enum.TryParse<NotificationChannelKind>(channelKind.Trim(), ignoreCase: true, out var c)
                || !Enum.IsDefined(c))
            {
                return Results.Problem(
                    title: "Bad Request",
                    detail: $"Invalid channel kind filter '{channelKind}'. Expected Webhook, WebSocket, or InProcess.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            parsedChannel = c;
        }

        var query = new NotificationDeliveryQuery(
            Status: parsedStatus,
            ChannelKind: parsedChannel,
            EventType: eventType,
            Limit: Math.Clamp(limit ?? 50, 1, 200),
            Offset: Math.Max(offset ?? 0, 0));

        var page = await eligibleStore
            .ListOperationalAsync(tenantId, query, cancellationToken)
            .ConfigureAwait(false);

        string correlationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;
        return Results.Ok(new KernelOperationalNotificationDeliveriesResponse(
            CorrelationId: correlationId,
            Items: [.. page.Items.Select(KernelEligibleNotificationDeliveryResponse.From)],
            TotalCount: page.TotalCount,
            Limit: page.Limit,
            Offset: page.Offset));
    }

    private static async Task<IResult> ListQuarantinedOutboxAsync(
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        IOutboxQuarantineService quarantineService,
        bool? includeRequeued,
        string? streamKey,
        string? eventType,
        int? limit,
        int? offset,
        CancellationToken cancellationToken)
    {
        (IResult? denied, TenantId tenantId) = await KernelRuntimeOperationsEndpoints.AuthorizeOperatorAsync(
            httpContext,
            currentActor,
            authorityStore,
            clock,
            cancellationToken,
            requiredCapability: OperationsManageCapability,
            requirePlatformOperatorRole: true).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        var query = new OutboxQuarantineQuery(
            IncludeRequeued: includeRequeued ?? false,
            StreamKey: streamKey,
            EventType: eventType,
            Limit: Math.Clamp(limit ?? 50, 1, 200),
            Offset: Math.Max(offset ?? 0, 0));

        var page = await quarantineService
            .ListAsync(tenantId, query, cancellationToken)
            .ConfigureAwait(false);

        string correlationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;
        return Results.Ok(new KernelOutboxQuarantineResponse(
            CorrelationId: correlationId,
            Items: [.. page.Items.Select(KernelOutboxQuarantineItemResponse.From)],
            TotalCount: page.TotalCount,
            Limit: page.Limit,
            Offset: page.Offset));
    }

    private static async Task<IResult> RequeueQuarantinedOutboxAsync(
        Guid quarantineId,
        [FromBody] KernelOutboxRequeueRequest? request,
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        IOutboxQuarantineService quarantineService,
        CancellationToken cancellationToken)
    {
        (IResult? denied, TenantId tenantId) = await KernelRuntimeOperationsEndpoints.AuthorizeOperatorAsync(
            httpContext,
            currentActor,
            authorityStore,
            clock,
            cancellationToken,
            requiredCapability: OperationsManageCapability,
            requirePlatformOperatorRole: true).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
        {
            return Results.Problem(
                title: "Bad Request",
                detail: "A non-empty audit reason is required to requeue a quarantined outbox event.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = await quarantineService
            .RequeueAsync(tenantId, quarantineId, currentActor.Actor!.Id, request.Reason, cancellationToken)
            .ConfigureAwait(false);

        string correlationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;
        return result.Status switch
        {
            OutboxRequeueStatus.Requeued when result.Item is not null => Results.Ok(new KernelOutboxRequeueResponse(
                CorrelationId: correlationId,
                Item: KernelOutboxQuarantineItemResponse.From(result.Item))),
            OutboxRequeueStatus.NotFound => Results.Problem(
                title: "Not Found",
                detail: "No quarantined outbox message with the specified identifier exists in this tenant.",
                statusCode: StatusCodes.Status404NotFound),
            _ => Results.Problem(
                title: "Conflict",
                detail: result.ConflictDetail ?? "The quarantined outbox event has already been requeued or claimed concurrently.",
                statusCode: StatusCodes.Status409Conflict),
        };
    }
}

/// <summary>Operational response containing a bounded page of per-recipient deferred notification deliveries.</summary>
public sealed record KernelOperationalNotificationDeliveriesResponse(
    string CorrelationId,
    IReadOnlyList<KernelEligibleNotificationDeliveryResponse> Items,
    int TotalCount,
    int Limit,
    int Offset);

/// <summary>Operational response containing a bounded page of quarantined outbox messages.</summary>
public sealed record KernelOutboxQuarantineResponse(
    string CorrelationId,
    IReadOnlyList<KernelOutboxQuarantineItemResponse> Items,
    int TotalCount,
    int Limit,
    int Offset);

/// <summary>Representation of a quarantined outbox message and any manual requeue attribution.</summary>
public sealed record KernelOutboxQuarantineItemResponse(
    Guid QuarantineId,
    Guid OutboxMessageId,
    Guid EventId,
    string StreamKey,
    string EventType,
    int Attempts,
    string Reason,
    string? LastError,
    DateTimeOffset EnqueuedAt,
    DateTimeOffset QuarantinedAt,
    DateTimeOffset? RequeuedAt,
    string? RequeuedBy,
    string? RequeueReason)
{
    internal static KernelOutboxQuarantineItemResponse From(OutboxQuarantineItem item) =>
        new(
            item.QuarantineId,
            item.OutboxMessageId,
            item.EventId,
            item.StreamKey,
            item.EventType,
            item.Attempts,
            item.Reason,
            item.LastError,
            item.EnqueuedAt,
            item.QuarantinedAt,
            item.RequeuedAt,
            item.RequeuedBy,
            item.RequeueReason);
}

/// <summary>Request payload to atomically requeue a quarantined outbox message with audit attribution.</summary>
public sealed record KernelOutboxRequeueRequest(string Reason);

/// <summary>Response returned when a quarantined outbox message is atomically requeued.</summary>
public sealed record KernelOutboxRequeueResponse(
    string CorrelationId,
    KernelOutboxQuarantineItemResponse Item);
