using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Security.DependencyInjection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Folio.Ecrf.Endpoints;

/// <summary>
/// Body of <c>POST /api/v1/execution/forms/{formId}/verifications</c> and
/// <c>POST /api/v1/execution/forms/{formId}/reviews</c>.
/// When <see cref="Items"/> is omitted or empty, all non-blinded recorded observations on the form that do not yet
/// carry an active verification or review on their current revision are targeted.
/// </summary>
/// <param name="Items">Optional list of specific observations or item ids to verify or review.</param>
public sealed record FormObservationAssertionRequest(IReadOnlyList<FormObservationAssertionTarget>? Items = null);

/// <summary>One target observation in a form-level verification (SDV) or review (SDR) request.</summary>
/// <param name="ObservationId">Target kernel observation id (optional when <see cref="ItemId"/> is supplied).</param>
/// <param name="ItemId">Target form item id (optional when <see cref="ObservationId"/> is supplied).</param>
/// <param name="Revision">Expected observation revision; defaults to the observation's current revision when omitted.</param>
/// <param name="AssertionId">Optional client-chosen assertion id for idempotent replay.</param>
public sealed record FormObservationAssertionTarget(
    Guid? ObservationId = null,
    string? ItemId = null,
    int? Revision = null,
    Guid? AssertionId = null);

/// <summary>One recorded verification or review assertion returned by the form-level endpoints.</summary>
public sealed record FormObservationAssertionItemResponse(
    Guid AssertionId,
    Guid ObservationId,
    string ItemId,
    int Revision,
    string Kind,
    string AssertedBy,
    DateTimeOffset AssertedAt);

/// <summary>Response returned after recording form-level SDV (<c>Verified</c>) or SDR (<c>Reviewed</c>) assertions.</summary>
public sealed record FormObservationAssertionsResponse(
    Guid FormId,
    Guid EnrollmentId,
    string Kind,
    IReadOnlyList<FormObservationAssertionItemResponse> Assertions);

/// <summary>
/// Form-level source data verification (SDV) and medical/data review (SDR) endpoints (ADR-2621, ADR-PLATFORM-20261209).
/// Every write dispatches canonical kernel <see cref="VerifyObservation"/> or <see cref="ReviewObservation"/> commands
/// through <see cref="IKernelCommandSender"/>, preserving lock checks (<c>423</c>), open-query gates (<c>409</c>),
/// blinding masks, idempotency keys, and verbatim change reasons.
/// </summary>
internal static class FormReviewEndpoints
{
    public static IEndpointRouteBuilder MapFormReviewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(FormEndpoints.RoutePrefix)
            .RequireSignedInCaller("Form verification and review dispatch kernel commands authorized against the caller's grants at the form's enrollment.")
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("Execution forms");

        group.MapPost("/{formId:guid}/verifications", VerifyAsync)
            .WithName("ExecutionVerifyFormObservations")
            .WithSummary("Records source data verification (SDV) for one or more observations on a form via kernel VerifyObservation (observation.verify).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesKernelCommand<VerifyObservation>();

        group.MapPost("/{formId:guid}/reviews", ReviewAsync)
            .WithName("ExecutionReviewFormObservations")
            .WithSummary("Records medical or source data review (SDR) for one or more observations on a form via kernel ReviewObservation (observation.review).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesKernelCommand<ReviewObservation>();

        return endpoints;
    }

    internal static Task<Results<Created<FormObservationAssertionsResponse>, ProblemHttpResult>> VerifyAsync(
        Guid formId,
        FormObservationAssertionRequest? request,
        HttpContext context,
        ICollectionInstanceRecords forms,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken,
        [FromServices] IModuleTenantContextFactory<ExecutionModuleDbContext>? contexts = null,
        [FromServices] IKernelReadAccess? access = null) =>
        AssertObservationsAsync(
            formId,
            request,
            isVerification: true,
            context,
            forms,
            sender,
            changeReason,
            contexts,
            access,
            cancellationToken);

    internal static Task<Results<Created<FormObservationAssertionsResponse>, ProblemHttpResult>> ReviewAsync(
        Guid formId,
        FormObservationAssertionRequest? request,
        HttpContext context,
        ICollectionInstanceRecords forms,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken,
        [FromServices] IModuleTenantContextFactory<ExecutionModuleDbContext>? contexts = null,
        [FromServices] IKernelReadAccess? access = null) =>
        AssertObservationsAsync(
            formId,
            request,
            isVerification: false,
            context,
            forms,
            sender,
            changeReason,
            contexts,
            access,
            cancellationToken);

    private static async Task<Results<Created<FormObservationAssertionsResponse>, ProblemHttpResult>> AssertObservationsAsync(
        Guid formId,
        FormObservationAssertionRequest? request,
        bool isVerification,
        HttpContext context,
        ICollectionInstanceRecords forms,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        IModuleTenantContextFactory<ExecutionModuleDbContext>? contexts,
        IKernelReadAccess? access,
        CancellationToken cancellationToken)
    {
        var tenant = KernelRequestTenant.Get(context);
        var id = CollectionInstanceId.FromGuid(formId);

        if (await forms.FindAsync(tenant, id, cancellationToken).ConfigureAwait(false) is not { } record)
        {
            return TypedResults.Problem(
                title: "Not found",
                detail: $"Form {formId:D} does not exist.",
                statusCode: StatusCodes.Status404NotFound);
        }

        if (access is not null
            && !await access.CanSeeAsync(tenant, NodeRef.For(record.EnrollmentId), cancellationToken).ConfigureAwait(false))
        {
            return TypedResults.Problem(
                title: "Not visible",
                detail: $"You may not see form {formId:D}.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (record.Locks.Any(l => l.Kind == LockKind.Locked && l.Scope.Kind != NodeKinds.Observation))
        {
            return KernelErrorEndpoints.Problem(AssertionErrors.Locked);
        }

        HashSet<string> blindedItemIds = new(StringComparer.Ordinal);
        HashSet<ObservationId> blindedObservationIds = [];
        if (access is not null)
        {
            var canUnblind = await access.CanUnblindAsync(tenant, record.EnrollmentId, cancellationToken).ConfigureAwait(false);
            var masks = await access.MaskAsync(tenant, FormEndpoints.CollectFormNodes(record), cancellationToken).ConfigureAwait(false);
            (blindedItemIds, blindedObservationIds) = await FormEndpoints.ResolveBlindedFormTargetsAsync(
                tenant,
                record,
                masks,
                canUnblind,
                context.RequestServices,
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (record.BlindedItemIds is not null)
            {
                blindedItemIds.UnionWith(record.BlindedItemIds);
            }

            if (record.BlindedObservationIds is not null)
            {
                blindedObservationIds.UnionWith(record.BlindedObservationIds);
            }
        }

        var expectedKind = isVerification ? AssertionKind.Verified : AssertionKind.Reviewed;
        var verb = isVerification ? "verify" : "review";
        var targets = new List<(CollectedValueView Value, int Revision, AssertionId AssertionId)>();

        if (request?.Items is { Count: > 0 } requestedItems)
        {
            foreach (var item in requestedItems)
            {
                if (item is null
                    || ((item.ObservationId is null || item.ObservationId == Guid.Empty)
                        && string.IsNullOrWhiteSpace(item.ItemId)))
                {
                    return BadRequest($"Each {verb} target must specify observation_id or item_id.");
                }

                if (item.Revision is <= 0)
                {
                    return BadRequest($"Revision for a {verb} target must be a positive integer.");
                }

                CollectedValueView? matched = null;
                if (item.ObservationId is { } obsGuid && obsGuid != Guid.Empty)
                {
                    var obsId = ObservationId.FromGuid(obsGuid);
                    matched = record.Values.FirstOrDefault(v => v.ObservationId == obsId);
                }
                else if (!string.IsNullOrWhiteSpace(item.ItemId))
                {
                    var trimmedItem = item.ItemId.Trim();
                    matched = record.Values.FirstOrDefault(v => string.Equals(v.ItemId, trimmedItem, StringComparison.Ordinal));
                }

                if (matched is null)
                {
                    return TypedResults.Problem(
                        title: "Observation not found",
                        detail: $"Target observation does not exist on form {formId:D}.",
                        statusCode: StatusCodes.Status404NotFound);
                }

                if (blindedObservationIds.Contains(matched.ObservationId) || blindedItemIds.Contains(matched.ItemId))
                {
                    return TypedResults.Problem(
                        title: "Blinded observation",
                        detail: $"You may not {verb} blinded item '{matched.ItemId}' on form {formId:D}.",
                        statusCode: StatusCodes.Status403Forbidden);
                }

                if (FormQueryScopes.IsLocked(record, matched.ObservationId))
                {
                    return KernelErrorEndpoints.Problem(AssertionErrors.Locked);
                }

                var assertionId = item.AssertionId is { } chosen && chosen != Guid.Empty
                    ? AssertionId.FromGuid(chosen)
                    : AssertionId.New();
                targets.Add((matched, item.Revision ?? matched.Revision, assertionId));
            }
        }
        else
        {
            if (record.Values.Count == 0)
            {
                return BadRequest($"Form {formId:D} has no recorded observations to {verb}.");
            }

            var visibleValues = record.Values
                .Where(v => !blindedObservationIds.Contains(v.ObservationId) && !blindedItemIds.Contains(v.ItemId))
                .ToList();
            if (visibleValues.Count == 0)
            {
                return TypedResults.Problem(
                    title: "Blinded form",
                    detail: $"Form {formId:D} has no unblinded observations available to {verb}.",
                    statusCode: StatusCodes.Status403Forbidden);
            }

            foreach (var value in visibleValues)
            {
                var alreadyAsserted = record.Assertions.Any(a =>
                    a.Kind == expectedKind
                    && a.RetractedAt is null
                    && a.Target == NodeRef.For(value.ObservationId)
                    && a.Revision == value.Revision);
                if (!alreadyAsserted)
                {
                    if (FormQueryScopes.IsLocked(record, value.ObservationId))
                    {
                        return KernelErrorEndpoints.Problem(AssertionErrors.Locked);
                    }

                    targets.Add((value, value.Revision, AssertionId.New()));
                }
            }

            if (targets.Count == 0)
            {
                return KernelErrorEndpoints.Problem(
                    isVerification ? AssertionErrors.AlreadyVerified : AssertionErrors.AlreadyReviewed);
            }
        }

        if (contexts is not null)
        {
            var targetObsIds = targets.Select(t => t.Value.ObservationId).ToHashSet();
            await using var db = contexts.Create(tenant);
            var hasActiveFormQuery = await db.FormQueries.AsNoTracking()
                .AnyAsync(
                    q => q.FormId == id
                        && targetObsIds.Contains(q.ObservationId)
                        && (q.Status == FormQueryStatus.Open || q.Status == FormQueryStatus.Answered),
                    cancellationToken)
                .ConfigureAwait(false);
            if (hasActiveFormQuery)
            {
                return KernelErrorEndpoints.Problem(AssertionErrors.QueryOpen);
            }
        }

        var baseKey = FormEndpoints.IdempotencyKey(context);
        var reason = changeReason.Read(context) ?? string.Empty;
        var recorded = new List<FormObservationAssertionItemResponse>(targets.Count);

        foreach (var (value, revision, assertionId) in targets)
        {
            var commandKey = targets.Count == 1 || string.IsNullOrWhiteSpace(baseKey)
                ? baseKey
                : $"{baseKey}:{value.ObservationId.Value:D}:r{revision}";

            CommandResult<AssertionState> result = isVerification
                ? await sender.SendAsync(
                    new VerifyObservation(
                        tenant,
                        assertionId,
                        record.EnrollmentId,
                        value.ObservationId,
                        revision,
                        commandKey,
                        reason),
                    cancellationToken: cancellationToken).ConfigureAwait(false)
                : await sender.SendAsync(
                    new ReviewObservation(
                        tenant,
                        assertionId,
                        record.EnrollmentId,
                        value.ObservationId,
                        revision,
                        commandKey,
                        reason),
                    cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.Error is { } error)
            {
                return KernelErrorEndpoints.Problem(error);
            }

            var state = result.Value!;
            recorded.Add(new FormObservationAssertionItemResponse(
                state.AssertionId.Value,
                value.ObservationId.Value,
                value.ItemId,
                state.Revision ?? revision,
                state.Kind.ToString(),
                state.AssertedBy,
                state.AssertedAt));
        }

        return TypedResults.Created(
            $"{FormEndpoints.RoutePrefix}/{formId:D}",
            new FormObservationAssertionsResponse(
                formId,
                record.EnrollmentId.Value,
                expectedKind.ToString(),
                recorded));
    }

    private static ProblemHttpResult BadRequest(string detail) =>
        TypedResults.Problem(title: "Invalid assertion request", detail: detail, statusCode: StatusCodes.Status400BadRequest);
}
