using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using Cadence.Modules.Intelligence.Domain;

using Microsoft.Extensions.AI;

namespace Cadence.Modules.Intelligence.Application;

/// <summary>The metadata of a governed run an auditor may see: never the prompt, the tool results or the answer.</summary>
/// <param name="StudyRef">The study the run read in (<c>study:&lt;id&gt;</c>), for a governed run.</param>
/// <param name="Outcome">How it ended, in snake case (<c>proposed</c>, <c>halted</c>, ...), for a governed run.</param>
/// <param name="ProposalRef">The kernel Proposal it wrote, when it proposed.</param>
/// <param name="PlanContentHash">The content hash of the plan it stored, when it stored one.</param>
/// <param name="ToolCalls">How many tool calls it made, when it succeeded.</param>
public sealed record GovernedRunMetadata(string? StudyRef, string? Outcome, string? ProposalRef, string? PlanContentHash, int? ToolCalls);

/// <summary>
/// How a governed run is written to the interaction ledger (ADR-2630 §4.2): the request as JSON with its study, tools and
/// opening messages; a successful run's answer as a JSON summary naming its outcome and Proposal; a failed run's reason
/// prefixed with its outcome code. All three are covered by the entry's content hash. The same layout is read back for
/// idempotent replays and for the auditor view.
/// </summary>
public static class GovernedRunRecord
{
    /// <summary>The <c>kind</c> of a governed run's request JSON.</summary>
    public const string Kind = "governed_run";

    /// <summary>The longest failure reason the ledger keeps.</summary>
    public const int MaxFailureReason = 2000;

    /// <summary>The request JSON: kind, study, allowed tools and the opening messages.</summary>
    public static string RequestJson(string studyRef, IEnumerable<string> tools, IEnumerable<ChatMessage> messages) =>
        JsonSerializer.Serialize(new
        {
            kind = Kind,
            study_ref = studyRef,
            tools = tools.Order(StringComparer.Ordinal).ToArray(),
            messages = messages.Select(m => new { role = m.Role.Value, text = m.Text }).ToArray(),
        });

    /// <summary>A successful run's summary: outcome, Proposal, plan hash, counts and the final answer.</summary>
    public static string ResponseJson(
        AgentRunOutcome outcome, string? proposalRef, string? planContentHash, int toolCalls, int claimsKept, int dropped, string? answer) =>
        JsonSerializer.Serialize(new
        {
            outcome = Code(outcome),
            proposal_ref = proposalRef,
            plan_content_hash = planContentHash,
            tool_calls = toolCalls,
            claims_kept = claimsKept,
            dropped,
            answer,
        });

    /// <summary>A failed run's reason: its outcome code, then why, cut to <see cref="MaxFailureReason"/> characters.</summary>
    public static string FailureReason(AgentRunOutcome outcome, string reason)
    {
        var text = $"{Code(outcome)}: {reason}";
        return text.Length <= MaxFailureReason ? text : text[..MaxFailureReason];
    }

    /// <summary><paramref name="outcome"/> in snake case, as the ledger and the API name it.</summary>
    public static string Code(AgentRunOutcome outcome) => JsonNamingPolicy.SnakeCaseLower.ConvertName(outcome.ToString());

    /// <summary>The outcome named by <paramref name="code"/>, or null.</summary>
    public static AgentRunOutcome? FromCode(string? code) =>
        Enum.GetValues<AgentRunOutcome>().Cast<AgentRunOutcome?>().FirstOrDefault(o => Code(o!.Value) == code);

    /// <summary>The auditor-safe metadata of <paramref name="run"/>; all null for a run that is not a governed run.</summary>
    public static GovernedRunMetadata Read(AgentRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var study = Property(run.RequestJson, "kind") == Kind ? Property(run.RequestJson, "study_ref") : null;
        if (study is null)
        {
            return new(null, null, null, null, null);
        }

        if (run.Status == AgentRunStatus.Succeeded)
        {
            return new(
                study,
                Property(run.ResponseText, "outcome"),
                Property(run.ResponseText, "proposal_ref"),
                Property(run.ResponseText, "plan_content_hash"),
                Number(run.ResponseText, "tool_calls"));
        }

        var outcome = run.FailureReason is { } reason && reason.IndexOf(':', StringComparison.Ordinal) is > 0 and var colon
            ? reason[..colon]
            : null;
        return new(study, FromCode(outcome) is null ? null : outcome, null, null, null);
    }

    private static string? Property(string? json, string name) =>
        Element(json, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? Number(string? json, string name) =>
        Element(json, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number) ? number : null;

    private static JsonElement? Element(string? json, string name)
    {
        if (string.IsNullOrWhiteSpace(json) || !json.TrimStart().StartsWith('{'))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty(name, out var value) ? value.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
