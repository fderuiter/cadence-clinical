using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Evaluation.Runs;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Modules.Intelligence.Endpoints;

/// <summary>
/// Server-side evaluation (ADR-2634 §4.4): the server runs a task configuration version on its pinned evaluation set,
/// loaded from the sets it ships, and stores the run with its server execution statement through
/// <c>RecordEvaluationRun</c>. Only such a run can back a qualification; a record a client submits is stored as imported.
/// </summary>
public static class EvaluationExecutionEndpoints
{
    /// <summary>Maps the execution route onto the module's <c>/api/v1/ai</c> group.</summary>
    public static RouteGroupBuilder MapEvaluationExecution(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapPost("/tasks/{key}/versions/{version:int}/evaluation-runs/execute", ExecuteAsync)
            .WithName("AiExecuteEvaluationRun")
            .WithSummary("Runs the task configuration version on its pinned evaluation set on the server, on the deterministic fake provider unless a real one is enabled, and stores the server-attested run (evaluation_run.record, ADR-2634).")
            .ProducesKernelErrors([
                .. KernelErrors.CommandPipeline,
                .. RaisesKernelErrorsAttribute.Of(typeof(RecordEvaluationRun))!,
                IntelligenceErrors.EvaluationSetUnavailable,
                IntelligenceErrors.EvaluationProviderNotAllowed,
                IntelligenceErrors.ProviderUnavailable,
                IntelligenceErrors.InferenceRefused,
            ]);
        return group;
    }

    internal static async Task<Results<Ok<EvaluationRunStateResponse>, ProblemHttpResult>> ExecuteAsync(
        string key,
        int version,
        HttpContext context,
        ServerEvaluationRunner runner,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        var result = await runner.ExecuteAsync(
            new ServerEvaluationRequest(
                KernelRequestTenant.Get(context),
                key,
                version,
                IntelligenceEndpoints.Caller(context.User) ?? string.Empty,
                context.Request.Headers[IntelligenceEndpoints.IdempotencyKeyHeader].ToString(),
                changeReason.Read(context) ?? string.Empty),
            cancellationToken).ConfigureAwait(false);
        return result.Value is { } state ? TypedResults.Ok(EvaluationRunStateResponse.From(state)) : KernelErrorEndpoints.Problem(result.Error!);
    }
}
