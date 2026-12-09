using System;
using System.Collections.Generic;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Evaluation;

namespace Cadence.Modules.Intelligence.Application;

/// <summary>What a person asks a governed agent task to do in one study (ADR-2633, K-AI-6).</summary>
/// <param name="Tenant">The tenant, from the caller's signed identity.</param>
/// <param name="Requester">The person the agent acts for; never a service account or another agent.</param>
/// <param name="TaskKey">The task configuration's key.</param>
/// <param name="Study">The study the run reads in and proposes for.</param>
/// <param name="Input">The person's request, in their words.</param>
/// <param name="IdempotencyKey">The caller's key; a retry with the same key returns the first run instead of running again.</param>
/// <param name="ReasonForChange">The caller's signed reason, recorded on the ledger commands.</param>
public sealed record InteractiveAgentRequest(
    TenantId Tenant,
    Actor Requester,
    string TaskKey,
    StudyId Study,
    string Input,
    string IdempotencyKey,
    string ReasonForChange);

/// <summary>How a governed run ended, beyond the ledger's Succeeded or Failed.</summary>
public enum AgentRunOutcome
{
    /// <summary>The run wrote exactly one kernel Proposal.</summary>
    Proposed,

    /// <summary>The model declined because the data does not support an answer; nothing was proposed.</summary>
    Abstained,

    /// <summary>The model declined because the request is outside the task; nothing was proposed.</summary>
    Refused,

    /// <summary>A kill switch, a suspension or a spent budget stopped the run between turns; nothing was proposed.</summary>
    Halted,

    /// <summary>The run used its turns, tool calls, tokens or wall-clock time; nothing was proposed.</summary>
    LimitReached,

    /// <summary>The model call or a tool call failed, timed out or was cancelled; nothing was proposed.</summary>
    ModelFailed,

    /// <summary>The final answer was not the structured output the task asks for, or asked for a capability the task may not request.</summary>
    InvalidOutput,

    /// <summary>No claim survived citation checking (K-AI-4); nothing was proposed.</summary>
    NotGrounded,

    /// <summary>The host refused to store the plan or the kernel refused the Proposal.</summary>
    ProposalRefused,
}

/// <summary>The result of one governed run.</summary>
/// <param name="RunId">The ledger entry.</param>
/// <param name="Status">Succeeded (proposed, abstained or refused) or Failed.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Configuration">The task configuration version it ran (K-AI-5).</param>
/// <param name="Model">The model id after any tier was resolved.</param>
/// <param name="ProposalRef">The kernel Proposal it wrote (<c>proposal:&lt;id&gt;</c>), when it proposed.</param>
/// <param name="PlanContentHash">The content hash of the stored plan, when one was stored.</param>
/// <param name="Reason">Why nothing was proposed, when nothing was: the runtime's reason, or the model's stated reason when it abstained or refused.</param>
/// <param name="ToolCalls">How many tool calls the run made, refused ones included.</param>
/// <param name="InputTokens">Input tokens used across every turn.</param>
/// <param name="OutputTokens">Output tokens used across every turn.</param>
/// <param name="Replayed">True when this is the stored result of an earlier request with the same idempotency key.</param>
public sealed record InteractiveAgentResult(
    Guid RunId,
    AgentRunStatus Status,
    AgentRunOutcome Outcome,
    ConfigurationRef Configuration,
    string Model,
    string? ProposalRef,
    string? PlanContentHash,
    string? Reason,
    int ToolCalls,
    long InputTokens,
    long OutputTokens,
    bool Replayed = false);

/// <summary>The bounds of one governed run (ADR-2636 §4.4), on top of the sandbox's own.</summary>
/// <param name="MaxTurns">The most model calls (turns) a run may make.</param>
/// <param name="MaxToolCalls">The most tool calls a run may make in all.</param>
/// <param name="MaxTotalTokens">The most input plus output tokens a run may use.</param>
/// <param name="WallClock">The longest a run may take, on the kernel clock and the sandbox deadline.</param>
/// <param name="RequestTimeout">The longest one model call may take.</param>
/// <param name="MaxInputLength">The longest request text a person may send.</param>
public sealed record InteractiveAgentOptions(
    int MaxTurns,
    int MaxToolCalls,
    long MaxTotalTokens,
    TimeSpan WallClock,
    TimeSpan RequestTimeout,
    int MaxInputLength)
{
    /// <summary>Eight turns, 24 tool calls, 200 000 tokens, five minutes, two minutes a call and 4000 characters of input.</summary>
    public static InteractiveAgentOptions Default { get; } = new(8, 24, 200_000, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(2), 4000);
}

/// <summary>
/// What a task's proposals may ask a person to do: the kernel capabilities its Proposal may request. Registered next to
/// the task configuration; a run whose output requests anything else proposes nothing. A task without a profile is
/// bounded by the kernel's own Propose checks only.
/// </summary>
/// <param name="TaskKey">The task configuration's key.</param>
/// <param name="ProposableCapabilities">The capability tokens its proposals may request.</param>
public sealed record AgentTaskProfile(string TaskKey, IReadOnlyList<string> ProposableCapabilities);
