using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Time;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Sandbox;
using Cadence.Modules.Intelligence.Tools;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Cadence.Modules.Intelligence.Application;

/// <summary>How the tool loop ended: the final answer, or why it stopped without one, and what the run used.</summary>
/// <param name="FinalText">The model's final answer, when it gave one.</param>
/// <param name="Stop">Why the loop stopped without an answer; null when it has one.</param>
/// <param name="StopReason">The stop explained, without any model output.</param>
/// <param name="InputTokens">Input tokens across every turn.</param>
/// <param name="OutputTokens">Output tokens across every turn.</param>
/// <param name="Turns">Model calls made.</param>
/// <param name="Scrubbed">What the outbound guard scrubbed across every turn, by category; null when nothing reported.</param>
internal sealed record AgentLoopResult(
    string? FinalText,
    AgentRunOutcome? Stop,
    string? StopReason,
    long InputTokens,
    long OutputTokens,
    int Turns,
    IReadOnlyDictionary<string, int>? Scrubbed);

/// <summary>
/// The bounded Microsoft.Extensions.AI tool loop of one governed run (ADR-2633 §4.4, ADR-2636 §4.4). Before every model
/// turn it asks <see cref="AgentGovernanceGate"/> again, so a kill switch, a suspension or a spent budget halts the run
/// at its next turn. Each turn offers only the session's allowed tools; each call the model asks for goes through the
/// <see cref="AgentToolSession"/>, which refuses tools outside the allow-list, reads as the agent for its requester and
/// wraps every result as untrusted data. Turns, tool calls, tokens and wall-clock time are bounded, inside the run's
/// <see cref="AgentSandbox"/>. The loop never writes: it returns the final answer for the caller to verify.
/// </summary>
internal sealed partial class AgentToolLoop(AgentGovernanceGate gate, IClock clock, InteractiveAgentOptions options, ILogger logger)
{
    public async Task<AgentLoopResult> RunAsync(
        TenantId tenant,
        TaskConfiguration configuration,
        string model,
        IChatClient client,
        AgentToolSession session,
        List<ChatMessage> messages,
        CancellationToken cancellationToken)
    {
        var started = clock.UtcNow;
        using var sandbox = AgentSandbox.Current is null
            ? AgentSandbox.Enter(tenant, session.Principal.RunId, new SandboxLimits(options.WallClock, options.MaxTurns, options.MaxTotalTokens))
            : null;
        var deadline = (sandbox ?? AgentSandbox.Current)!.Deadline;
        List<AITool> tools = [.. session.AsAIFunctions()];
        var chatOptions = new ChatOptions
        {
            ModelId = model,
            MaxOutputTokens = configuration.MaxOutputTokens,
            Tools = tools,
            ToolMode = tools.Count > 0 ? ChatToolMode.Auto : ChatToolMode.None,
        };

        var usage = new LoopUsage();
        var toolCalls = 0;
        for (var turn = 1; turn <= options.MaxTurns; turn++)
        {
            // Governance is read again before every model turn (ADR-2630 §4.2): nothing the model has done so far
            // outlives a kill switch, a suspension or a spent budget.
            if (await gate.RefusalAsync(tenant, configuration, usage.Total, cancellationToken).ConfigureAwait(false) is { } refusal)
            {
                LogHalted(logger, session.Principal.RunId, turn, refusal.Code);
                return usage.Stopped(AgentRunOutcome.Halted, $"Stopped before turn {turn}: {refusal.Message}", turn - 1);
            }

            if (clock.UtcNow - started >= options.WallClock || deadline.IsCancellationRequested)
            {
                return usage.Stopped(AgentRunOutcome.LimitReached, $"The run passed its {options.WallClock} wall-clock limit.", turn - 1);
            }

            var (response, stop, why) = await CallModelAsync(client, messages, chatOptions, deadline, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                return usage.Stopped(stop!.Value, why!, turn);
            }

            usage.Add(response);
            messages.AddRange(response.Messages);
            if (usage.Total > options.MaxTotalTokens)
            {
                return usage.Stopped(AgentRunOutcome.LimitReached, $"The run used more than its {options.MaxTotalTokens} tokens.", turn);
            }

            var calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
            if (calls.Count == 0)
            {
                return new AgentLoopResult(response.Text, null, null, usage.Input, usage.Output, turn, usage.ScrubbedOrNull);
            }

            if (toolCalls + calls.Count > options.MaxToolCalls)
            {
                return usage.Stopped(AgentRunOutcome.LimitReached, $"The run asked for more than its {options.MaxToolCalls} tool calls.", turn);
            }

            foreach (var call in calls)
            {
                toolCalls++;
                JsonElement result;
                try
                {
                    // Through the session: the allow-list, the requester-bound reads, the read set and the call log.
                    result = await session.InvokeAsync(call.Name, Arguments(call.Arguments), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return usage.Stopped(AgentRunOutcome.ModelFailed, "The request was cancelled during a tool call.", turn);
                }
#pragma warning disable CA1031 // A failing read fails the run and is recorded; it never escapes as a server error.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    LogToolFailed(logger, ex, session.Principal.RunId, call.Name);
                    return usage.Stopped(AgentRunOutcome.ModelFailed, $"The {call.Name} tool failed ({ex.GetType().Name}).", turn);
                }

                messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, result)]));
            }
        }

        return usage.Stopped(AgentRunOutcome.LimitReached, $"The run used its {options.MaxTurns} turns without a final answer.", options.MaxTurns);
    }

    private async Task<(ChatResponse? Response, AgentRunOutcome? Stop, string? Why)> CallModelAsync(
        IChatClient client, List<ChatMessage> messages, ChatOptions chatOptions, CancellationToken deadline, CancellationToken cancellationToken)
    {
        using var call = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline);
        call.CancelAfter(options.RequestTimeout);
        try
        {
            return (await client.GetResponseAsync(messages, chatOptions, call.Token).ConfigureAwait(false), null, null);
        }
        catch (SandboxLimitExceededException ex)
        {
            return (null, AgentRunOutcome.LimitReached, ex.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (null, AgentRunOutcome.ModelFailed, "The request was cancelled before the model answered.");
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return (null, AgentRunOutcome.LimitReached, $"The run passed its {options.WallClock} wall-clock limit.");
        }
        catch (OperationCanceledException)
        {
            return (null, AgentRunOutcome.ModelFailed, $"The model did not answer within {options.RequestTimeout.TotalSeconds:0} seconds.");
        }
#pragma warning disable CA1031 // Any provider failure fails the run and is recorded; it never escapes as a server error.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogModelFailed(logger, ex, chatOptions.ModelId ?? "?");
            return (null, AgentRunOutcome.ModelFailed, $"The model call failed ({ex.GetType().Name}).");
        }
    }

    /// <summary>The model's arguments as one JSON object, as the session's tools read them.</summary>
    private static JsonElement Arguments(IDictionary<string, object?>? arguments)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (name, value) in arguments ?? new Dictionary<string, object?>())
        {
            values[name] = value is JsonElement element
                ? element
                : JsonSerializer.SerializeToElement(value, AIJsonUtilities.DefaultOptions.GetTypeInfo(value?.GetType() ?? typeof(object)));
        }

        return JsonSerializer.SerializeToElement(values, IntelligenceToolsJsonContext.Default.DictionaryStringJsonElement);
    }

    // Only ids, counts and codes: prompts, tool results and answers can carry participant data.
    [LoggerMessage(EventId = 6331, Level = LogLevel.Information, Message = "Agent run {RunId} halted before turn {Turn}: {Code}")]
    private static partial void LogHalted(ILogger logger, Guid runId, int turn, string code);

    [LoggerMessage(EventId = 6332, Level = LogLevel.Warning, Message = "Agent run {RunId}: the {Tool} tool failed")]
    private static partial void LogToolFailed(ILogger logger, Exception exception, Guid runId, string tool);

    [LoggerMessage(EventId = 6333, Level = LogLevel.Warning, Message = "The model call for {Model} failed")]
    private static partial void LogModelFailed(ILogger logger, Exception exception, string model);

    /// <summary>Tokens and scrub counts summed over the run's turns.</summary>
    private sealed class LoopUsage
    {
        private Dictionary<string, int>? _scrubbed;

        public long Input { get; private set; }

        public long Output { get; private set; }

        public long Total => Input + Output;

        public IReadOnlyDictionary<string, int>? ScrubbedOrNull => _scrubbed;

        public void Add(ChatResponse response)
        {
            Input += Math.Max(0, response.Usage?.InputTokenCount ?? 0);
            Output += Math.Max(0, response.Usage?.OutputTokenCount ?? 0);
            if (response.AdditionalProperties is { } properties
                && properties.TryGetValue(AgentRunInference.ScrubCountsKey, out object? counts)
                && counts is IReadOnlyDictionary<string, int> scrubbed)
            {
                _scrubbed ??= new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var (category, count) in scrubbed)
                {
                    _scrubbed[category] = _scrubbed.GetValueOrDefault(category) + count;
                }
            }
        }

        public AgentLoopResult Stopped(AgentRunOutcome outcome, string reason, int turns) =>
            new(null, outcome, reason, Input, Output, turns, ScrubbedOrNull);
    }
}
