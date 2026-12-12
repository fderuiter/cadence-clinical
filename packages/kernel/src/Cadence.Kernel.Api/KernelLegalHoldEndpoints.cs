using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Isolated Kernel legal-hold governance endpoints (<c>PLAT-FEAT-703</c> Req 8):
/// <c>GET /api/v1/kernel/governance/legal-holds</c>,
/// <c>POST /api/v1/kernel/governance/legal-holds</c>,
/// <c>POST /api/v1/kernel/governance/legal-holds/{holdId}/release</c>, and
/// <c>GET /api/v1/kernel/governance/disposition-decisions</c>.
/// </summary>
public static class KernelLegalHoldEndpoints
{
    internal static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/governance/legal-holds", ListLegalHoldsAsync)
            .WithName("KernelListLegalHolds")
            .WithSummary("Lists active or historical legal holds for the caller's tenant.")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/governance/legal-holds", PlaceLegalHoldAsync)
            .WithName("KernelPlaceLegalHold")
            .WithSummary("Places an audited legal hold over a tenant, study, subject, or record class.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/governance/legal-holds/{holdId:guid}/release", ReleaseLegalHoldAsync)
            .WithName("KernelReleaseLegalHold")
            .WithSummary("Releases an active legal hold by appending an immutable release event.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/governance/disposition-decisions", ListDispositionDecisionsAsync)
            .WithName("KernelListDispositionDecisions")
            .WithSummary("Lists retained disposition decisions evaluated against the legal-hold guard.")
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    internal static async Task<Results<Ok<IReadOnlyList<KernelLegalHoldResponse>>, ProblemHttpResult>> ListLegalHoldsAsync(
        [FromQuery(Name = "include_released")] bool? includeReleased,
        HttpContext context,
        INodeVisibility visibility,
        ILegalHoldRegistry registry,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is null)
        {
            return TypedResults.Problem(
                title: "No accountable reader",
                detail: "Legal-hold inspection requires a named signed-in caller.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        NodeRef gate = NodeRef.For(tenant);
        var masks = await KernelReadMasking
            .MaskAsync(visibility, currentActor, tenant, [gate, gate.Unversioned()], cancellationToken)
            .ConfigureAwait(false);
        if ((masks.For(gate) ?? masks.For(gate.Unversioned())) is not null)
        {
            return KernelProblems.NotVisible("The requested governance scope is not visible under your current authority.");
        }

        IReadOnlyList<LegalHoldRecord> holds = includeReleased is true
            ? await registry.ListHistoryAsync(tenant, cancellationToken: cancellationToken).ConfigureAwait(false)
            : await registry.ListActiveAsync(tenant, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<KernelLegalHoldResponse> payload = [.. holds.Select(KernelLegalHoldResponse.From)];
        return TypedResults.Ok(payload);
    }

    internal static async Task<Results<Ok<KernelLegalHoldResponse>, ProblemHttpResult>> PlaceLegalHoldAsync(
        KernelPlaceLegalHoldRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.ScopeKey))
        {
            return KernelErrorEndpoints.Problem(LegalHoldErrors.ScopeKeyRequired);
        }

        if (!Enum.TryParse<LegalHoldScope>(request.Scope, ignoreCase: true, out LegalHoldScope parsedScope))
        {
            return KernelProblems.BadRequest("Invalid legal-hold scope", $"Unknown scope '{request.Scope}'. Use Tenant, Study, Subject, or RecordClass.");
        }

        string reason = (changeReason.Read(context) ?? request.Reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        string idempotencyKey = context.Request.Headers["Idempotency-Key"].FirstOrDefault()?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        Guid holdId = request.HoldId is { } given && given != Guid.Empty ? given : Guid.CreateVersion7();

        CommandResult<LegalHoldRecord> result = await sender.SendAsync(
            new PlaceLegalHold(tenant, holdId, parsedScope, request.ScopeKey.Trim(), idempotencyKey, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.IsSuccess
            ? TypedResults.Ok(KernelLegalHoldResponse.From(result.Value!))
            : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<KernelLegalHoldResponse>, ProblemHttpResult>> ReleaseLegalHoldAsync(
        Guid holdId,
        KernelReleaseLegalHoldRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        string reason = (changeReason.Read(context) ?? request?.Reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        string idempotencyKey = context.Request.Headers["Idempotency-Key"].FirstOrDefault()?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        CommandResult<LegalHoldRecord> result = await sender.SendAsync(
            new ReleaseLegalHold(tenant, holdId, idempotencyKey, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.IsSuccess
            ? TypedResults.Ok(KernelLegalHoldResponse.From(result.Value!))
            : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<IReadOnlyList<KernelDispositionDecisionResponse>>, ProblemHttpResult>> ListDispositionDecisionsAsync(
        HttpContext context,
        INodeVisibility visibility,
        ILegalHoldRegistry registry,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is null)
        {
            return TypedResults.Problem(
                title: "No accountable reader",
                detail: "Disposition-decision inspection requires a named signed-in caller.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        NodeRef gate = NodeRef.For(tenant);
        var masks = await KernelReadMasking
            .MaskAsync(visibility, currentActor, tenant, [gate, gate.Unversioned()], cancellationToken)
            .ConfigureAwait(false);
        if ((masks.For(gate) ?? masks.For(gate.Unversioned())) is not null)
        {
            return KernelProblems.NotVisible("The requested governance scope is not visible under your current authority.");
        }

        IReadOnlyList<DispositionDecisionRecord> decisions = await registry
            .ListDispositionDecisionsAsync(tenant, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<KernelDispositionDecisionResponse> payload = [.. decisions.Select(KernelDispositionDecisionResponse.From)];
        return TypedResults.Ok(payload);
    }
}

/// <summary>Request payload for placing a legal hold.</summary>
public sealed record KernelPlaceLegalHoldRequest(
    string Scope,
    string ScopeKey,
    string? Reason = null,
    Guid? HoldId = null);

/// <summary>Request payload for releasing a legal hold.</summary>
public sealed record KernelReleaseLegalHoldRequest(string? Reason = null);

/// <summary>Serialized legal-hold record.</summary>
public sealed record KernelLegalHoldResponse(
    Guid HoldId,
    Guid TenantId,
    string Scope,
    string ScopeKey,
    string Status,
    string Reason,
    string PlacedBy,
    DateTimeOffset PlacedAtUtc,
    string? ReleasedBy,
    DateTimeOffset? ReleasedAtUtc,
    string? ReleaseReason)
{
    /// <summary>Maps a <see cref="LegalHoldRecord"/> to its HTTP representation.</summary>
    public static KernelLegalHoldResponse From(LegalHoldRecord record) =>
        new(
            record.HoldId,
            record.TenantId.Value,
            record.Scope.ToString(),
            record.ScopeKey,
            record.Status.ToString(),
            record.Reason,
            record.PlacedBy,
            record.PlacedAtUtc,
            record.ReleasedBy,
            record.ReleasedAtUtc,
            record.ReleaseReason);
}

/// <summary>Serialized retained disposition decision record.</summary>
public sealed record KernelDispositionDecisionResponse(
    Guid DecisionId,
    Guid TenantId,
    string Scope,
    string ScopeKey,
    string RecordClass,
    string Operation,
    string Decision,
    string Reason,
    string ActorId,
    DateTimeOffset DecidedAtUtc,
    string? HoldSummaryJson)
{
    /// <summary>Maps a <see cref="DispositionDecisionRecord"/> to its HTTP representation.</summary>
    public static KernelDispositionDecisionResponse From(DispositionDecisionRecord record) =>
        new(
            record.DecisionId,
            record.TenantId.Value,
            record.Scope.ToString(),
            record.ScopeKey,
            record.RecordClass,
            record.Operation,
            record.Decision.ToString(),
            record.Reason,
            record.ActorId,
            record.DecidedAtUtc,
            record.HoldSummaryJson);
}
