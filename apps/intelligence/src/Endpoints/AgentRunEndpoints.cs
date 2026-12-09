using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Modules.Intelligence.Endpoints;

/// <summary>
/// The governed agent runtime's routes under <c>/api/v1/ai</c> (ADR-2630 §4.2, ADR-2633): a person runs a qualified
/// task in one study and gets back the run and the Proposal it wrote, and an auditor reads every run in the tenant as
/// ledger metadata with its integrity check. The tenant comes from the signed identity (<see cref="KernelTenantFilter"/>);
/// the requester is the signed subject, never a value from the body.
/// </summary>
public static class AgentRunEndpoints
{
    /// <summary>Why any signed-in caller may reach the run route.</summary>
    public const string RunReason =
        "Runs a qualified agent task for the signed-in caller as agent:<task> acting for them (K-AI-6): every read is masked for both, " +
        "StartAgentRun is authorized against agent_run.record, and the only write is a kernel Propose authorized as the agent for the caller.";

    /// <summary>Why any signed-in caller may reach the auditor route: the handler refuses everyone without an auditor role.</summary>
    public const string AuditReason =
        "Answers only callers holding an auditor or inspector role (403 otherwise), with ledger metadata of the caller's tenant under Row-Level Security; never prompts or answers.";

    /// <summary>Every error the run route can answer with.</summary>
    internal static readonly KernelError[] RunErrors =
    [
        .. KernelErrors.CommandPipeline,
        KernelErrors.AlreadyExists,
        KernelErrors.NotFound,
        IntelligenceErrors.TaskUnknown,
        IntelligenceErrors.ConfigurationUnqualified,
        IntelligenceErrors.ConfigurationChanged,
        IntelligenceErrors.AgentDisabled,
        IntelligenceErrors.BudgetExhausted,
        IntelligenceErrors.ProviderUnavailable,
        IntelligenceErrors.InferenceRefused,
        IntelligenceErrors.RunCompleted,
        IntelligenceErrors.RunNotYours,
        AgentRuntimeErrors.StudyNotVisible,
        AgentRuntimeErrors.AutonomyNotSupported,
        AgentRuntimeErrors.InvalidRequest,
        AgentRuntimeErrors.RuntimeUnavailable,
        AgentRuntimeErrors.RunInProgress,
    ];

    /// <summary>Maps the run and auditor routes.</summary>
    public static IEndpointRouteBuilder MapAgentRunEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup(IntelligenceEndpoints.RoutePrefix)
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("AI agents");

        group.MapPost("/tasks/{key}/runs", RunTaskAsync)
            .RequireSignedInCaller(RunReason)
            .WithName("AiRunTask")
            .WithSummary("Runs a qualified agent task in one study for the caller; returns the run, its outcome and the kernel Proposal it wrote (ADR-2633, K-AI-1).")
            .ProducesKernelErrors(RunErrors);

        group.MapGet("/audit/runs", ListAuditRunsAsync)
            .RequireSignedInCaller(AuditReason)
            .WithName("AiAuditRuns")
            .WithSummary("Every agent run in the tenant, newest first, as ledger metadata with its integrity check; auditors and inspectors only.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    internal static Task<Results<Ok<AgentTaskRunResponse>, ProblemHttpResult>> RunTaskAsync(
        string key,
        AgentTaskRunRequest request,
        HttpContext context,
        InteractiveAgentRunner runner,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken) =>
        RunTaskCoreAsync(KernelRequestTenant.Get(context), key, request, context, runner, changeReason, cancellationToken);

    internal static async Task<Results<Ok<AgentTaskRunResponse>, ProblemHttpResult>> RunTaskCoreAsync(
        TenantId tenant,
        string key,
        AgentTaskRunRequest? request,
        HttpContext context,
        InteractiveAgentRunner runner,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(changeReason);
        if (Requester(context) is not { } requester)
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ActorUnresolved);
        }

        if (context.Request.Headers[IntelligenceEndpoints.IdempotencyKeyHeader].ToString() is not { Length: > 0 } idempotencyKey)
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        if (changeReason.Read(context) is not { Length: > 0 } reason || string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        if (!NodeRef.TryParse(request?.StudyRef, out var study) || study.Kind != NodeKinds.Study)
        {
            return KernelErrorEndpoints.Problem(AgentRuntimeErrors.InvalidRequest.WithMessage("study_ref must name a study (study:<id>)."));
        }

        var result = await runner.RunAsync(
            new InteractiveAgentRequest(tenant, requester, key, new StudyId(study.Id), request!.Input ?? string.Empty, idempotencyKey, reason),
            cancellationToken).ConfigureAwait(false);
        return result.Value is { } run ? TypedResults.Ok(AgentTaskRunResponse.From(run)) : KernelErrorEndpoints.Problem(result.Error!);
    }

    internal static Task<Results<Ok<IReadOnlyList<AgentRunAuditResponse>>, ProblemHttpResult>> ListAuditRunsAsync(
        [FromQuery] string? task,
        [FromQuery(Name = "study_ref")] string? studyRef,
        [FromQuery] int? limit,
        HttpContext context,
        IAgentRunAudit audit,
        CancellationToken cancellationToken) =>
        ListAuditRunsCoreAsync(KernelRequestTenant.Get(context), task, studyRef, limit, context, audit, cancellationToken);

    internal static async Task<Results<Ok<IReadOnlyList<AgentRunAuditResponse>>, ProblemHttpResult>> ListAuditRunsCoreAsync(
        TenantId tenant,
        string? task,
        string? studyRef,
        int? limit,
        HttpContext context,
        IAgentRunAudit audit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(audit);
        if (!IsAuditor(context))
        {
            return KernelErrorEndpoints.Problem(AgentRuntimeErrors.AuditorRequired);
        }

        if (studyRef is not null && (!NodeRef.TryParse(studyRef, out var study) || study.Kind != NodeKinds.Study))
        {
            return KernelErrorEndpoints.Problem(AgentRuntimeErrors.InvalidRequest.WithMessage("study_ref must name a study (study:<id>)."));
        }

        var runs = await audit.RunsAsync(tenant, new AgentRunAuditQuery(task, studyRef, limit ?? 50), cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok<IReadOnlyList<AgentRunAuditResponse>>([.. runs.Select(AgentRunAuditResponse.From)]);
    }

    /// <summary>True when the signed caller holds an auditor or inspector role (<see cref="RoleNormalization.AUDITOR_ROLES"/>).</summary>
    internal static bool IsAuditor(HttpContext context) =>
        CallerScope.Principal(context) is { } principal
        && principal.Roles.Concat(principal.RawRoles).Any(r => RoleNormalization.AUDITOR_ROLES.Contains(r));

    /// <summary>The signed subject as a person, or null when the request names no accountable person.</summary>
    private static Actor? Requester(HttpContext context)
    {
        if (CallerScope.UserId(context) is not { } subject)
        {
            return null;
        }

        try
        {
            return Actor.Person(subject);
        }
        catch (ArgumentException)
        {
            // A reserved, service or agent id names no person an agent may act for (K-AI-6).
            return null;
        }
    }
}

/// <summary>A request to run an agent task.</summary>
/// <param name="StudyRef">The study the run reads in and proposes for (<c>study:&lt;id&gt;</c>).</param>
/// <param name="Input">What the caller asks, in their words.</param>
public sealed record AgentTaskRunRequest(string? StudyRef, string? Input);

/// <summary>A governed run's result.</summary>
/// <param name="RunId">The ledger entry.</param>
/// <param name="TaskKey">The task.</param>
/// <param name="TaskVersion">The configuration version it ran (K-AI-5).</param>
/// <param name="ConfigurationHash">The configuration's content hash.</param>
/// <param name="Model">The model id.</param>
/// <param name="Status">Succeeded or Failed, as the ledger records it.</param>
/// <param name="Outcome">How it ended: proposed, abstained, refused, halted, limit_reached, model_failed, invalid_output, not_grounded or proposal_refused.</param>
/// <param name="ProposalRef">The kernel Proposal it wrote, when it proposed; a person reviews and approves it.</param>
/// <param name="PlanContentHash">The stored plan's content hash, when one was stored.</param>
/// <param name="Reason">Why nothing was proposed, when nothing was.</param>
/// <param name="ToolCalls">How many tool calls it made.</param>
/// <param name="InputTokens">Input tokens used.</param>
/// <param name="OutputTokens">Output tokens used.</param>
/// <param name="Replayed">True when this answers a retry with the same idempotency key.</param>
public sealed record AgentTaskRunResponse(
    Guid RunId,
    string TaskKey,
    int TaskVersion,
    string ConfigurationHash,
    string Model,
    string Status,
    string Outcome,
    string? ProposalRef,
    string? PlanContentHash,
    string? Reason,
    int ToolCalls,
    long InputTokens,
    long OutputTokens,
    bool Replayed)
{
    internal static AgentTaskRunResponse From(InteractiveAgentResult r) =>
        new(
            r.RunId,
            r.Configuration.Key,
            r.Configuration.Version,
            r.Configuration.ContentHash,
            r.Model,
            r.Status.ToString(),
            GovernedRunRecord.Code(r.Outcome),
            r.ProposalRef,
            r.PlanContentHash,
            r.Reason,
            r.ToolCalls,
            r.InputTokens,
            r.OutputTokens,
            r.Replayed);
}

/// <summary>An agent run as an auditor sees it: who ran which configuration where, how it ended, and whether the entry is intact.</summary>
/// <param name="RunId">The run.</param>
/// <param name="TaskKey">The task.</param>
/// <param name="TaskVersion">The configuration version (K-AI-5).</param>
/// <param name="ConfigurationHash">The configuration's content hash at the time of the run.</param>
/// <param name="Provider">The provider.</param>
/// <param name="Model">The model id.</param>
/// <param name="RequestedBy">The person the agent acted for (K-AI-6).</param>
/// <param name="Status">Started, Succeeded or Failed.</param>
/// <param name="StartedAt">When it was recorded.</param>
/// <param name="CompletedAt">When it ended.</param>
/// <param name="InputTokens">Input tokens used.</param>
/// <param name="OutputTokens">Output tokens used.</param>
/// <param name="CostUsd">What the tokens cost, when priced.</param>
/// <param name="StudyRef">The study a governed run read in.</param>
/// <param name="Outcome">How a governed run ended.</param>
/// <param name="ProposalRef">The kernel Proposal a governed run wrote.</param>
/// <param name="PlanContentHash">The content hash of the plan it stored.</param>
/// <param name="FailureReason">Why it failed, as the runtime wrote it; never the model's output.</param>
/// <param name="InferenceSupplier">The supplier the model call went to (ADR-2636).</param>
/// <param name="InferenceLocality">InDeployment or External.</param>
/// <param name="InferencePolicy">The tenant inference policy.</param>
/// <param name="InferenceResidency">The tenant's residency code.</param>
/// <param name="ScrubCounts">What the outbound guard scrubbed, by category (counts only).</param>
/// <param name="ContentHash">The completed entry's integrity hash.</param>
/// <param name="ContentHashVerified">True when the stored hash matches the entry as read.</param>
public sealed record AgentRunAuditResponse(
    Guid RunId,
    string TaskKey,
    int TaskVersion,
    string ConfigurationHash,
    string Provider,
    string Model,
    string RequestedBy,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    long InputTokens,
    long OutputTokens,
    decimal? CostUsd,
    string? StudyRef,
    string? Outcome,
    string? ProposalRef,
    string? PlanContentHash,
    string? FailureReason,
    string? InferenceSupplier,
    string? InferenceLocality,
    string? InferencePolicy,
    string? InferenceResidency,
    string? ScrubCounts,
    string? ContentHash,
    bool ContentHashVerified)
{
    internal static AgentRunAuditResponse From(AgentRun r)
    {
        var governed = GovernedRunRecord.Read(r);
        return new(
            r.Id,
            r.TaskKey,
            r.TaskVersion,
            r.ConfigurationHash,
            r.Provider,
            r.Model,
            r.RequestedBy,
            r.Status.ToString(),
            r.StartedAt,
            r.CompletedAt,
            r.InputTokens,
            r.OutputTokens,
            r.CostUsd,
            governed.StudyRef,
            governed.Outcome,
            governed.ProposalRef,
            governed.PlanContentHash,
            r.FailureReason,
            r.InferenceSupplier,
            r.InferenceLocality,
            r.InferencePolicy,
            r.InferenceResidency,
            r.ScrubCounts,
            r.ContentHash,
            r.ContentHash is not null && string.Equals(r.ContentHash, r.ComputeContentHash(), StringComparison.Ordinal));
    }
}
