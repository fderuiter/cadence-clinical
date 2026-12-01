using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Modules.Intelligence.Domain;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cadence.Modules.Intelligence.Tools;

/// <summary>
/// One run's view of the tools (ADR-2633 §4.4): the allowed tools only, one principal, one <see cref="RunReadSet"/>
/// and a log of every call, refused ones included. Every result comes back wrapped as untrusted data.
/// </summary>
public sealed partial class AgentToolSession
{
    private readonly Dictionary<string, IAgentTool> tools;
    private readonly IClock clock;
    private readonly ILogger logger;
    private readonly Lock gate = new();
    private readonly List<ToolCallRecord> calls = [];

    internal AgentToolSession(AgentPrincipal principal, IReadOnlyList<IAgentTool> allowed, IClock clock, ILogger? logger = null)
    {
        Principal = principal;
        Tools = allowed;
        tools = allowed.ToDictionary(t => t.Name, StringComparer.Ordinal);
        this.clock = clock;
        this.logger = logger ?? NullLogger.Instance;
        ReadSet = new RunReadSet();
    }

    /// <summary>Who the tools read as.</summary>
    public AgentPrincipal Principal { get; }

    /// <summary>The tools this run may call, by name.</summary>
    public IReadOnlyList<IAgentTool> Tools { get; }

    /// <summary>Everything the run has been shown.</summary>
    public RunReadSet ReadSet { get; }

    /// <summary>Every call so far, in order.</summary>
    public IReadOnlyList<ToolCallRecord> Calls
    {
        get
        {
            lock (gate)
            {
                return [.. calls];
            }
        }
    }

    /// <summary>
    /// Calls <paramref name="tool"/> with <paramref name="arguments"/> and returns the wrapped result. A tool not on the
    /// allow-list is refused and logged without running.
    /// </summary>
    public async ValueTask<JsonElement> InvokeAsync(string tool, JsonElement arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var started = clock.UtcNow;
        bool isRegistered = tools.TryGetValue(tool, out var found);
        ToolOutcome outcome = isRegistered
            ? await found!.InvokeAsync(new AgentToolContext(Principal, ReadSet), arguments, cancellationToken).ConfigureAwait(false)
            : ToolOutcome.Failure(ToolErrors.NotAllowed, $"The tool '{tool}' is not available to this task.");
        var finished = clock.UtcNow;

        lock (gate)
        {
            calls.Add(new ToolCallRecord(tool, outcome.ErrorCode, started, finished));
        }

        string loggedTool = ResolveLoggedToolName(tool, found);
        long elapsedMs = Math.Max(0L, (long)(finished - started).TotalMilliseconds);
        if (outcome.ErrorCode is { } errorCode)
        {
            LogToolCallFailed(logger, loggedTool, Principal.RunId, Principal.Agent.Id, Principal.Requester.Id, errorCode, elapsedMs);
        }
        else
        {
            LogToolCallSucceeded(logger, loggedTool, Principal.RunId, Principal.Agent.Id, Principal.Requester.Id, elapsedMs);
        }

        return ToolResultEnvelope.WrapAsElement(tool, outcome);
    }

    /// <summary>The allowed tools as <see cref="AIFunction"/>s for an <c>IChatClient</c> (Microsoft.Extensions.AI).</summary>
    public IReadOnlyList<AIFunction> AsAIFunctions() => [.. Tools.Select(t => new SessionAIFunction(this, t))];

    private static string ResolveLoggedToolName(string tool, IAgentTool? found)
    {
        if (found is not null)
        {
            return found.Name;
        }

        return TaskConfiguration.KeyPattern().IsMatch(tool) ? tool : "<unrecognized>";
    }

    // Tool arguments and payloads can carry participant data, so only tool names, run/actor ids, error codes and durations are logged.
    [LoggerMessage(EventId = 6321, Level = LogLevel.Information, Message = "Agent tool call {Tool} in run {RunId} ({AgentId} for {RequesterId}) succeeded in {ElapsedMs} ms")]
    private static partial void LogToolCallSucceeded(ILogger logger, string tool, Guid runId, string agentId, string requesterId, long elapsedMs);

    [LoggerMessage(EventId = 6322, Level = LogLevel.Information, Message = "Agent tool call {Tool} in run {RunId} ({AgentId} for {RequesterId}) failed with {ErrorCode} in {ElapsedMs} ms")]
    private static partial void LogToolCallFailed(ILogger logger, string tool, Guid runId, string agentId, string requesterId, string errorCode, long elapsedMs);
}

/// <summary>One tool call: the tool, the error code if it failed (null on success), and when it ran.</summary>
public sealed record ToolCallRecord(string Tool, string? ErrorCode, DateTimeOffset StartedAt, DateTimeOffset FinishedAt);
