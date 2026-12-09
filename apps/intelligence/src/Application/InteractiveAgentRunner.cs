using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Evaluation;
using Cadence.Modules.Intelligence.Grounding;
using Cadence.Modules.Intelligence.Tools;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Cadence.Modules.Intelligence.Application;

/// <summary>
/// The governed agent runtime (ADR-2630 §4.2, ADR-2633): one person asks one qualified task to work in one study. The
/// runtime picks the newest configuration version the tenant qualified (ADR-2631), refuses tasks that do not write
/// proposals, checks that the agent acting for the requester may see the study (K-AI-3, K-AI-6), records the run in the
/// ledger, and runs the bounded tool loop (<see cref="AgentToolLoop"/>), which asks the kill switches, the qualification
/// and the budget again before every turn. The final answer is parsed, its citations verified (K-AI-4), and the only
/// write is one kernel Proposal through <see cref="AgentProposalWriter"/>, as the agent for the requester with the model
/// and configuration version (K-AI-1, K-AI-5, K-PROV-3). The run is then completed in the ledger with its outcome.
/// </summary>
public sealed partial class InteractiveAgentRunner(
    ITaskConfigurationCatalog catalog,
    IModelProviderRegistry providers,
    IRunChatClientFactory clients,
    IAgentLedger ledger,
    IKernelCommandSender sender,
    IClock clock,
    InteractiveAgentOptions options,
    IEnumerable<AgentTaskProfile> profiles,
    ILogger<InteractiveAgentRunner> logger,
    AgentToolCatalog? tools = null,
    IAgentVisibility? visibility = null,
    IPlanArtifactStore? plans = null,
    IAgentProposalGateway? gateway = null)
{
    private readonly AgentGovernanceGate _gate = new(ledger, clock);

    /// <summary>Runs <paramref name="request"/>; a refusal before the run is recorded is the error, anything later is the result.</summary>
    public async Task<CommandResult<InteractiveAgentResult>> RunAsync(InteractiveAgentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Invalid(request) is { } invalid)
        {
            return AgentRuntimeErrors.InvalidRequest.WithMessage(invalid);
        }

        if (tools is null || visibility is null || plans is null || gateway is null)
        {
            return AgentRuntimeErrors.RuntimeUnavailable;
        }

        var versions = catalog.Versions(request.TaskKey);
        if (versions.Count == 0)
        {
            return IntelligenceErrors.TaskUnknown;
        }

        var qualifications = (await ledger.QualificationsAsync(request.Tenant, cancellationToken).ConfigureAwait(false))
            .Where(q => q.TaskKey == request.TaskKey)
            .ToDictionary(q => q.TaskVersion);
        var configuration = versions.FirstOrDefault(c => TaskQualification.WhyNotUsable(qualifications.GetValueOrDefault(c.Version), c) is null);
        if (configuration is null)
        {
            return IntelligenceErrors.ConfigurationUnqualified.WithMessage(
                TaskQualification.WhyNotUsable(qualifications.GetValueOrDefault(versions[0].Version), versions[0])!);
        }

        if (configuration.Level is not (AutonomyLevel.Draft or AutonomyLevel.ApproveToExecute))
        {
            return AgentRuntimeErrors.AutonomyNotSupported.WithMessage(
                $"{configuration.Key} v{configuration.Version} is {configuration.Level}; this runtime writes only proposals (Draft or ApproveToExecute).");
        }

        if (providers.Find(configuration.Provider) is not { } provider || provider.ResolveModel(configuration.Model) is not { } model)
        {
            return IntelligenceErrors.ProviderUnavailable;
        }

        if (await _gate.ControlRefusalAsync(request.Tenant, configuration.Key, 0, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            return refusal;
        }

        var runId = RunIdFor(request);
        if (await ledger.FindRunAsync(request.Tenant, runId, cancellationToken).ConfigureAwait(false) is { } earlier)
        {
            return Replay(earlier, configuration);
        }

        var principal = new AgentPrincipal(request.Tenant, Actor.AutomationAgent(configuration.Key), request.Requester, runId);
        var study = NodeRef.For(request.Study);
        if ((await visibility.MaskAsync(principal, [study], cancellationToken).ConfigureAwait(false)).ContainsKey(study))
        {
            return AgentRuntimeErrors.StudyNotVisible;
        }

        ToolAllowList allowList;
        try
        {
            allowList = ToolAllowList.For(configuration, tools);
        }
        catch (ArgumentException ex)
        {
            return AgentRuntimeErrors.RuntimeUnavailable.WithMessage(ex.Message);
        }

        if (Instructions(configuration, study) is not { } instructions)
        {
            return AgentRuntimeErrors.InvalidRequest.WithMessage(
                $"{configuration.Key} v{configuration.Version} needs instruction values a governed run does not supply.");
        }

        var routed = await clients.CreateAsync(new AgentRunCall(request.Tenant, runId, configuration, provider, model), cancellationToken).ConfigureAwait(false);
        if (routed is not { IsSuccess: true, Value: { } run })
        {
            return routed.Error!;
        }

        List<ChatMessage> messages = [new(ChatRole.System, instructions), new(ChatRole.User, request.Input.Trim())];
        var started = await sender.SendAsync(
            new StartAgentRun(
                request.Tenant,
                runId,
                configuration,
                model,
                GovernedRunRecord.RequestJson(study.ToString(), allowList.Names, messages),
                $"intelligence:run:{runId:N}:start",
                request.ReasonForChange),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!started.IsSuccess)
        {
            return started.Error!;
        }

        var session = tools.OpenSession(principal, allowList);
        var loop = await new AgentToolLoop(_gate, clock, options, logger)
            .RunAsync(request.Tenant, configuration, model, run.Client, session, messages, cancellationToken).ConfigureAwait(false);
        var finished = loop.Stop is { } stop
            ? Finish.Failed(stop, loop.StopReason!)
            : await ProposeAsync(request, configuration, model, session, loop, cancellationToken).ConfigureAwait(false);

        var completed = await sender.SendAsync(
            new CompleteAgentRun(
                request.Tenant,
                runId,
                finished.Succeeded,
                finished.Succeeded
                    ? GovernedRunRecord.ResponseJson(finished.Outcome, finished.ProposalRef, finished.PlanHash, session.Calls.Count, finished.ClaimsKept, finished.Dropped, loop.FinalText)
                    : null,
                finished.Succeeded ? null : GovernedRunRecord.FailureReason(finished.Outcome, finished.Reason!),
                loop.InputTokens,
                loop.OutputTokens,
                provider.Cost(model, loop.InputTokens, loop.OutputTokens),
                $"intelligence:run:{runId:N}:complete",
                request.ReasonForChange,
                run.Inference is { } inference ? inference with { Scrubbed = loop.Scrubbed ?? new Dictionary<string, int>() } : null),
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
        if (!completed.IsSuccess)
        {
            LogCompletionFailed(logger, runId, completed.Error!.Code);
            return completed.Error!;
        }

        LogRun(logger, runId, configuration.Key, configuration.Version, GovernedRunRecord.Code(finished.Outcome), session.Calls.Count, loop.Turns);
        return CommandResult<InteractiveAgentResult>.Success(new InteractiveAgentResult(
            runId,
            completed.Value,
            finished.Outcome,
            configuration.Ref,
            model,
            finished.ProposalRef,
            finished.PlanHash,
            finished.Reason,
            session.Calls.Count,
            loop.InputTokens,
            loop.OutputTokens));
    }

    /// <summary>
    /// The run id for <paramref name="request"/>: derived from the tenant, the requester, the task and the caller's
    /// idempotency key, so a retry finds the first run instead of calling the model again.
    /// </summary>
    internal static Guid RunIdFor(InteractiveAgentRequest request)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(
            $"intelligence.GovernedRun:{request.Tenant.Value:D}:{request.Requester.Id}:{request.TaskKey}:{request.IdempotencyKey}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    private async Task<Finish> ProposeAsync(
        InteractiveAgentRequest request,
        TaskConfiguration configuration,
        string model,
        AgentToolSession session,
        AgentLoopResult loop,
        CancellationToken cancellationToken)
    {
        var answer = AgentRunOutputParser.Parse(loop.FinalText);
        switch (answer.Outcome)
        {
            case null:
                return Finish.Failed(AgentRunOutcome.InvalidOutput, answer.Reason!);
            case AgentOutcome.Abstained:
                return Finish.Declined(AgentRunOutcome.Abstained, answer.Reason!);
            case AgentOutcome.Refused:
                return Finish.Declined(AgentRunOutcome.Refused, answer.Reason!);
        }

        var output = answer.Output!;
        var allowed = profiles.Where(p => p.TaskKey == configuration.Key).SelectMany(p => p.ProposableCapabilities).ToHashSet(StringComparer.Ordinal);
        if (profiles.Any(p => p.TaskKey == configuration.Key)
            && output.RequestedCapabilities.FirstOrDefault(c => !allowed.Contains(c)) is { } outside)
        {
            return Finish.Failed(AgentRunOutcome.InvalidOutput, $"The task may not propose '{outside}'.");
        }

        // A proposal is AI output entering a person's workflow, so governance is asked once more before it is written.
        if (await _gate.RefusalAsync(request.Tenant, configuration, loop.InputTokens + loop.OutputTokens, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            return Finish.Failed(AgentRunOutcome.Halted, $"Stopped before proposing: {refusal.Message}");
        }

        var written = await new AgentProposalWriter(plans!, gateway!, clock).WriteAsync(
            session,
            new AgentRunProvenance(model, configuration.Key, configuration.Version, configuration.ContentHash).Validate(),
            request.Study,
            output,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var kept = written.Grounded.Claims.Count;
        var dropped = written.Grounded.Dropped.Count;
        return written.Status switch
        {
            ProposalWriteStatus.Proposed => new Finish(
                AgentRunOutcome.Proposed, true, NodeRef.For(written.Proposal!.ProposalId).ToString(), written.PlanContentHash, null, kept, dropped),
            ProposalWriteStatus.NotGrounded => Finish.Failed(AgentRunOutcome.NotGrounded, written.Problem!),
            ProposalWriteStatus.Invalid => Finish.Failed(AgentRunOutcome.InvalidOutput, written.Problem!),
            _ => Finish.Failed(AgentRunOutcome.ProposalRefused, written.Error is { } error ? $"{error.Code}: {written.Problem}" : written.Problem!),
        };
    }

    private string? Invalid(InteractiveAgentRequest request)
    {
        if (request.Tenant.IsEmpty)
        {
            return "The run needs a tenant.";
        }

        if (request.Requester is not { Kind: ActorKind.Person, RequestedBy: null })
        {
            return "An agent runs for a signed-in person only (K-AI-6).";
        }

        if (string.IsNullOrWhiteSpace(request.TaskKey))
        {
            return "Name the task.";
        }

        if (request.Study.Value == Guid.Empty)
        {
            return "Name the study (study_ref).";
        }

        if (string.IsNullOrWhiteSpace(request.Input) || request.Input.Length > options.MaxInputLength)
        {
            return $"Give the request in 1 to {options.MaxInputLength} characters.";
        }

        return string.IsNullOrWhiteSpace(request.IdempotencyKey) ? "Send an Idempotency-Key header." : null;
    }

    /// <summary>
    /// The system prompt: the configuration's instructions (with <c>{{study_ref}}</c> filled when it asks for it), the
    /// untrusted-data rule (ADR-2633 §4.5), the output contract and the configuration's output schema. Null when the
    /// instructions need values a governed run does not have.
    /// </summary>
    private static string? Instructions(TaskConfiguration configuration, NodeRef study)
    {
        var placeholders = PromptTemplate.Placeholders(configuration.Instructions);
        if (placeholders.Any(p => p != "study_ref"))
        {
            return null;
        }

        var values = placeholders.Count == 0
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { ["study_ref"] = study.ToString() };
        var builder = new StringBuilder(PromptTemplate.Render(configuration.Instructions, values))
            .Append("\n\n").Append(ToolDataPolicy.SystemNotice)
            .Append("\n\n").Append(AgentRunOutputParser.OutputContract);
        if (!string.IsNullOrWhiteSpace(configuration.OutputSchema))
        {
            builder.Append("\n\nThe proposal object must match this JSON Schema:\n").Append(configuration.OutputSchema);
        }

        return builder.ToString();
    }

    private static CommandResult<InteractiveAgentResult> Replay(AgentRun earlier, TaskConfiguration configuration)
    {
        if (earlier.Status == AgentRunStatus.Started)
        {
            return AgentRuntimeErrors.RunInProgress;
        }

        var metadata = GovernedRunRecord.Read(earlier);
        var outcome = GovernedRunRecord.FromCode(metadata.Outcome)
            ?? (earlier.Status == AgentRunStatus.Succeeded ? AgentRunOutcome.Proposed : AgentRunOutcome.ModelFailed);
        var reason = earlier.FailureReason is { } failure && failure.IndexOf(": ", StringComparison.Ordinal) is > 0 and var at
            ? failure[(at + 2)..]
            : earlier.FailureReason;
        var ran = configuration.Key == earlier.TaskKey && configuration.Version == earlier.TaskVersion
            ? configuration.Ref
            : new ConfigurationRef(earlier.TaskKey, earlier.TaskVersion, earlier.ConfigurationHash);
        return CommandResult<InteractiveAgentResult>.Success(new InteractiveAgentResult(
            earlier.Id,
            earlier.Status,
            outcome,
            ran,
            earlier.Model,
            metadata.ProposalRef,
            metadata.PlanContentHash,
            reason,
            metadata.ToolCalls ?? 0,
            earlier.InputTokens,
            earlier.OutputTokens,
            Replayed: true));
    }

    // Prompts, tool results and answers can carry participant data, so only ids, counts and codes are logged.
    [LoggerMessage(EventId = 6334, Level = LogLevel.Information, Message = "Governed run {RunId} of {TaskKey} v{TaskVersion} ended {Outcome} ({ToolCalls} tool calls, {Turns} turns)")]
    private static partial void LogRun(ILogger logger, Guid runId, string taskKey, int taskVersion, string outcome, int toolCalls, int turns);

    [LoggerMessage(EventId = 6335, Level = LogLevel.Error, Message = "Governed run {RunId} could not be completed in the ledger: {Code}")]
    private static partial void LogCompletionFailed(ILogger logger, Guid runId, string code);

    /// <summary>How the run ends, before it is completed in the ledger.</summary>
    private sealed record Finish(
        AgentRunOutcome Outcome, bool Succeeded, string? ProposalRef, string? PlanHash, string? Reason, int ClaimsKept = 0, int Dropped = 0)
    {
        public static Finish Failed(AgentRunOutcome outcome, string reason) => new(outcome, false, null, null, reason);

        public static Finish Declined(AgentRunOutcome outcome, string reason) => new(outcome, true, null, null, reason);
    }
}
