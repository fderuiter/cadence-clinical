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
using Cadence.Kernel.Time;
using Cadence.Kernel.Validation;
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
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Folio.Ecrf.Endpoints;

/// <summary>One edit-check finding targeting a form, returned by <c>POST /api/v1/execution/forms/{formId}/edit-checks/run</c>.</summary>
public sealed record FormEditCheckFindingResponse(
    Guid FindingId,
    string PackKey,
    string RuleId,
    string Severity,
    string Status,
    string? Variable,
    string Message);

/// <summary>Result of running study collection edit checks for a form and reconciling automated system queries.</summary>
public sealed record RunFormEditChecksResponse(
    Guid FormId,
    Guid StudyId,
    Guid? RunId,
    int TotalFindings,
    int OpenSystemQueryCount,
    IReadOnlyList<FormEditCheckFindingResponse> Findings);

/// <summary>
/// Explicit form-level edit-check execution endpoint (K-RULE-3, K-FIND-1, ADR-PLATFORM-20261209).
/// Invokes <see cref="ICollectionValidationService.ValidateStudyCollectionsAsync"/> and reconciles automated
/// <see cref="FormQueryOrigin.System"/> discrepancy queries via <see cref="EvaluateEditChecksOnCollectionChanged"/>.
/// </summary>
internal static class FormEditCheckEndpoints
{
    public static IEndpointRouteBuilder MapFormEditCheckEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(FormEndpoints.RoutePrefix)
            .RequireSignedInCaller("Running form edit checks evaluates study collection rules and reconciles automated system discrepancy queries.")
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("Execution forms");

        group.MapPost("/{formId:guid}/edit-checks/run", RunAsync)
            .WithName("ExecutionRunFormEditChecks")
            .WithSummary("Evaluates pinned study collection edit checks for the form and reconciles automated System discrepancy queries (K-RULE-3).")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status423Locked)
            .ProducesKernelErrors(
                KernelErrors.ActorUnresolved,
                KernelErrors.AuthorizationDenied,
                KernelErrors.NotFound,
                AssertionErrors.Locked);

        return endpoints;
    }

    internal static async Task<Results<Ok<RunFormEditChecksResponse>, ProblemHttpResult>> RunAsync(
        Guid formId,
        HttpContext context,
        ICollectionInstanceRecords forms,
        IClock clock,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken,
        [FromServices] ICollectionValidationService? validation = null,
        [FromServices] IValidationFindings? findingsReader = null,
        [FromServices] EvaluateEditChecksOnCollectionChanged? reconciler = null,
        [FromServices] IModuleTenantContextFactory<ExecutionModuleDbContext>? contexts = null,
        [FromServices] IKernelReadAccess? access = null)
    {
        var tenant = KernelRequestTenant.Get(context);
        var id = CollectionInstanceId.FromGuid(formId);

        if (await forms.FindScopeStateAsync(tenant, id, cancellationToken).ConfigureAwait(false) is not { } scopeState)
        {
            return TypedResults.Problem(
                title: "Not found",
                detail: $"Form {formId:D} does not exist.",
                statusCode: StatusCodes.Status404NotFound);
        }

        if (access is not null
            && !await access.CanSeeAsync(tenant, NodeRef.For(scopeState.EnrollmentId), cancellationToken).ConfigureAwait(false))
        {
            return TypedResults.Problem(
                title: "Not visible",
                detail: $"You may not see form {formId:D}.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (scopeState.Locks.Any(l => l.Kind == LockKind.Locked))
        {
            return KernelErrorEndpoints.Problem(AssertionErrors.Locked);
        }

        if (validation is null)
        {
            return TypedResults.Ok(new RunFormEditChecksResponse(formId, scopeState.StudyId.Value, null, 0, 0, []));
        }

        var evaluatedAt = clock.UtcNow;
        var asOf = DateOnly.FromDateTime(evaluatedAt.UtcDateTime);
        var rawKey = FormEndpoints.IdempotencyKey(context);
        var idempotencyKey = string.IsNullOrWhiteSpace(rawKey)
            ? $"edit-check:run:{formId:D}:{evaluatedAt.ToUnixTimeMilliseconds()}"
            : rawKey;
        var reason = changeReason.Read(context);
        var runReason = string.IsNullOrWhiteSpace(reason)
            ? $"Explicit form edit-check run for form {formId:D}"
            : reason.Trim();
        var metadata = new CommandMetadata(Guid.NewGuid(), null);

        var validationResult = await validation.ValidateStudyCollectionsAsync(
            tenant,
            scopeState.StudyId,
            asOf,
            evaluatedAt,
            idempotencyKey,
            runReason,
            metadata,
            cancellationToken).ConfigureAwait(false);

        Guid? runId = null;
        IReadOnlyList<ValidationFindingView> allFindings;
        if (validationResult.IsSuccess)
        {
            var resultValue = validationResult.Value;
            runId = resultValue?.RunOutcome?.RunId.Value;
            allFindings = resultValue?.Findings ?? [];
        }
        else if (validationResult.Error?.Code == KernelErrors.AlreadyExists.Code && findingsReader is not null)
        {
            var page = await findingsReader.ListAsync(
                tenant,
                new FindingQuery(scopeState.StudyId) { Stage = ValidationStage.Collection, Take = FindingQuery.MaxTake },
                cancellationToken).ConfigureAwait(false);
            allFindings = page.Findings;
        }
        else
        {
            return KernelErrorEndpoints.Problem(validationResult.Error!);
        }

        var formFindings = allFindings
            .Where(f => f.Stage == ValidationStage.Collection
                && f.Target.Kind == FindingTargetKind.DatasetRecord
                && Guid.TryParse(f.Target.Key, out var targetFormGuid)
                && targetFormGuid == formId)
            .ToList();

        if (reconciler is not null && formFindings.Count > 0)
        {
            await reconciler.ReconcileAutomatedQueriesAsync(tenant, formFindings, metadata, cancellationToken).ConfigureAwait(false);
        }

        var canUnblind = access is not null
            && await access.CanUnblindAsync(tenant, scopeState.EnrollmentId, cancellationToken).ConfigureAwait(false);
        var visibleFindings = canUnblind
            ? formFindings
            : formFindings.Where(f => f.BlindedVariables is null or { Count: 0 }).ToList();

        var openSystemQueryCount = 0;
        if (contexts is not null)
        {
            await using var db = contexts.Create(tenant);
            openSystemQueryCount = await db.FormQueries.AsNoTracking()
                .CountAsync(
                    q => q.FormId == id
                        && q.Origin == FormQueryOrigin.System
                        && (q.Status == FormQueryStatus.Open || q.Status == FormQueryStatus.Answered),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var responses = visibleFindings
            .Select(f => new FormEditCheckFindingResponse(
                f.Id.Value,
                f.PackKey,
                f.RuleId,
                f.Severity.ToString(),
                f.Status.ToString(),
                f.Target.Variable,
                f.Message))
            .ToList();

        return TypedResults.Ok(new RunFormEditChecksResponse(
            formId,
            scopeState.StudyId.Value,
            runId,
            responses.Count,
            openSystemQueryCount,
            responses));
    }
}
