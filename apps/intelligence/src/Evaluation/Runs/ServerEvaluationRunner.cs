using System;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Evaluation.Sets;

using Microsoft.Extensions.Configuration;

namespace Cadence.Modules.Intelligence.Evaluation.Runs;

/// <summary>How the server runs evaluations.</summary>
/// <param name="AllowRealProvider">
/// False (the default, and always in CI) runs evaluations on the deterministic fake provider only. True lets a
/// configuration's real provider answer the cases; set it explicitly with <see cref="AllowRealProviderKey"/>.
/// </param>
public sealed record ServerEvaluationOptions(bool AllowRealProvider = false)
{
    /// <summary>The configuration key that lets server evaluations call a real provider.</summary>
    public const string AllowRealProviderKey = "Intelligence:Evaluation:AllowRealProvider";

    /// <summary>The options <paramref name="configuration"/> sets; the defaults without one.</summary>
    public static ServerEvaluationOptions From(IConfiguration? configuration) =>
        new(bool.TryParse(configuration?[AllowRealProviderKey], out var allow) && allow);
}

/// <summary>One evaluation the server is asked to run.</summary>
/// <param name="Tenant">The tenant the run is stored in.</param>
/// <param name="TaskKey">The task configuration's key.</param>
/// <param name="TaskVersion">The configuration version to evaluate.</param>
/// <param name="ExecutedBy">The kernel actor id of the person asking, recorded in the server execution statement.</param>
/// <param name="IdempotencyKey">The request's idempotency key; the run's id is derived from it, so a retry stores nothing twice.</param>
/// <param name="ReasonForChange">Why the run is recorded.</param>
public sealed record ServerEvaluationRequest(
    TenantId Tenant, string TaskKey, int TaskVersion, string ExecutedBy, string IdempotencyKey, string ReasonForChange);

/// <summary>
/// Runs a task configuration's evaluation on the server and stores the server-attested record (ADR-2634 §4.4): the
/// configuration must be one this deployment ships, complete enough to qualify; its pinned set must ship with the server
/// and verify against the pinned hash (<see cref="IEvaluationSetCatalog"/>); the cases run through the inference layer on
/// the configuration's provider, which must be the deterministic fake unless <see cref="ServerEvaluationOptions.AllowRealProvider"/>
/// is set. The record gets the server's execution statement (who asked, when, against which configuration and set
/// hashes, from which source, with which harness) inside its hash, is sealed with <see cref="ServerEvaluationSeal"/> and
/// stored through <c>RecordEvaluationRun</c> with origin server. Only such a run can back a qualification.
/// </summary>
public sealed class ServerEvaluationRunner(
    ITaskConfigurationCatalog catalog,
    IEvaluationSetCatalog sets,
    IModelProviderRegistry providers,
    IRunChatClientFactory clients,
    IEvaluationRuns runs,
    EvaluationHarness harness,
    ServerEvaluationSeal seal,
    IKernelCommandSender sender,
    IClock clock,
    ServerEvaluationOptions options)
{
    /// <summary>The harness name and module version recorded in every server execution statement.</summary>
    public static string HarnessName { get; } =
        $"cadence-evaluation-harness/{typeof(EvaluationHarness).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown"}";

    /// <summary>Runs the evaluation and stores it; the result is the stored run, or why there is none.</summary>
    public async Task<CommandResult<EvaluationRunState>> ExecuteAsync(ServerEvaluationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return KernelErrors.IdempotencyKeyRequired;
        }

        if (string.IsNullOrWhiteSpace(request.ReasonForChange))
        {
            return KernelErrors.ReasonForChangeRequired;
        }

        if (string.IsNullOrWhiteSpace(request.ExecutedBy))
        {
            return KernelErrors.ActorUnresolved;
        }

        if (catalog.Find(request.TaskKey, request.TaskVersion) is not { } configuration)
        {
            return IntelligenceErrors.TaskUnknown;
        }

        if (configuration.QualificationGaps() is { Length: > 0 } gaps)
        {
            return IntelligenceErrors.ConfigurationNotQualifiable.WithMessage(string.Join(" ", gaps));
        }

        // A retry with the same key finds the run it stored instead of calling the model again.
        var runId = RunIdFor(request.Tenant, request.IdempotencyKey);
        if (await runs.FindAsync(request.Tenant, runId, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing.Origin == EvaluationRunOrigin.Server && existing.TaskKey == configuration.Key && existing.TaskVersion == configuration.Version
                ? CommandResult<EvaluationRunState>.Success(StateOf(existing))
                : KernelErrors.IdempotencyConflict;
        }

        var set = sets.Resolve(configuration.EvaluationSet!);
        if (!set.Succeeded)
        {
            return IntelligenceErrors.EvaluationSetUnavailable.WithMessage(string.Join(" ", set.Errors));
        }

        if (providers.Find(configuration.Provider) is not { } provider || provider.ResolveModel(configuration.Model) is not { } model)
        {
            return IntelligenceErrors.ProviderUnavailable;
        }

        if (!string.Equals(provider.Name, ProviderInfo.FakeName, StringComparison.Ordinal) && !options.AllowRealProvider)
        {
            return IntelligenceErrors.EvaluationProviderNotAllowed.WithMessage(
                $"{configuration.Key} v{configuration.Version} runs on '{provider.Name}'. Set {ServerEvaluationOptions.AllowRealProviderKey} to run its evaluation on that provider.");
        }

        var routed = await clients.CreateAsync(new AgentRunCall(request.Tenant, runId, configuration, provider, model), cancellationToken).ConfigureAwait(false);
        if (routed is not { IsSuccess: true, Value: { } run })
        {
            return routed.Error!;
        }

        var target = new ServerEvaluationTarget(configuration, provider, run.Client, model, clock);
        var executed = await harness.RunAsync(
            new EvaluationRequest(target, set.Set!, set.Ref!, configuration.AcceptanceCriteria!, Judge: null, AllowRealProvider: options.AllowRealProvider),
            cancellationToken).ConfigureAwait(false);
        var record = executed with
        {
            RunId = runId,
            ServerExecution = new ServerExecution(
                ServerExecution.ServerOrigin,
                request.ExecutedBy,
                clock.UtcNow,
                configuration.ContentHash,
                set.Ref!.ContentHash,
                set.Source!,
                HarnessName),
        };
        return await sender.SendAsync(
            new RecordEvaluationRun(
                request.Tenant,
                record.ToJson(),
                request.IdempotencyKey,
                request.ReasonForChange,
                EvaluationRunOrigin.Server,
                seal.Seal(request.Tenant, record.ContentHash())),
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>The run id a server evaluation stores under for <paramref name="idempotencyKey"/> in <paramref name="tenant"/>.</summary>
    public static Guid RunIdFor(TenantId tenant, string idempotencyKey)
    {
        ArgumentNullException.ThrowIfNull(idempotencyKey);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"intelligence.ServerEvaluation:{tenant.Value:D}:{idempotencyKey}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static EvaluationRunState StateOf(EvaluationRun run) =>
        new(
            run.RunId,
            new ConfigurationRef(run.TaskKey, run.TaskVersion, run.ConfigurationHash),
            run.EvaluationSetHash,
            run.RecordHash,
            run.Accepted,
            EvaluationRunRecord.FromJson(run.RecordJson).Verdict.Reasons,
            run.Origin);
}
