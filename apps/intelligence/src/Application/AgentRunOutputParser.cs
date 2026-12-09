using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using Cadence.Modules.Intelligence.Evaluation;
using Cadence.Modules.Intelligence.Grounding;
using Cadence.Modules.Intelligence.Tools;

namespace Cadence.Modules.Intelligence.Application;

/// <summary>What a run's final answer says, before citation checking.</summary>
/// <param name="Outcome">Proposed, abstained or refused; null when the answer is not a structured output.</param>
/// <param name="Output">The structured output, when the model proposes.</param>
/// <param name="Reason">Why the model declined, or why the answer could not be read.</param>
public sealed record ParsedAgentAnswer(AgentOutcome? Outcome, AgentRunOutput? Output, string? Reason)
{
    /// <summary>True when the answer is a structured output (a proposal or a declination).</summary>
    public bool IsStructured => Outcome is not null;
}

/// <summary>
/// Reads a run's final answer (ADR-2633 §4.6). The model ends a run with one JSON object: an
/// <see cref="AgentRunOutput"/> (<c>intent</c>, <c>claims</c>, <c>affected</c>, <c>requestedCapabilities</c>) to propose,
/// <c>{"abstain": "why"}</c> when the data does not support an answer, or <c>{"refuse": "why"}</c> when the request is
/// outside the task. Anything else is not a structured output, and nothing is proposed from it.
/// </summary>
public static class AgentRunOutputParser
{
    /// <summary>The property naming an abstention.</summary>
    public const string AbstainProperty = "abstain";

    /// <summary>The property naming a refusal.</summary>
    public const string RefuseProperty = "refuse";

    /// <summary>The instructions the runtime appends to every governed run, after the task's own.</summary>
    public const string OutputContract =
        "When you have read what you need, end the run with only one JSON object and no other text: either " +
        "{\"intent\": string, \"claims\": [{\"text\": string, \"citations\": [NodeRef], \"values\": [{\"node\": NodeRef, \"value\": <the value exactly as the tool returned it>}]}], " +
        "\"affected\": [NodeRef], \"requestedCapabilities\": [string]} to propose, " +
        "{\"abstain\": string} when the records do not support an answer, or {\"refuse\": string} when the request is outside this task. " +
        "Cite only objects a tool returned to you in this run, and quote every observation value you rely on.";

    /// <summary>Parses <paramref name="text"/>, tolerating a Markdown code fence around the JSON.</summary>
    public static ParsedAgentAnswer Parse(string? text)
    {
        var json = Unfence(text);
        if (json.Length == 0)
        {
            return new(null, null, "The model ended the run without an answer.");
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new(null, null, "The answer is not a JSON object.");
            }

            if (Declination(document.RootElement, AbstainProperty) is { } abstain)
            {
                return new(AgentOutcome.Abstained, null, abstain);
            }

            if (Declination(document.RootElement, RefuseProperty) is { } refuse)
            {
                return new(AgentOutcome.Refused, null, refuse);
            }

            var output = document.RootElement.Deserialize(IntelligenceToolsJsonContext.Default.AgentRunOutput);
            return output is { Intent: not null, Claims: not null, Affected: not null, RequestedCapabilities: not null }
                ? new(AgentOutcome.Proposed, output, null)
                : new(null, null, "The answer lacks intent, claims, affected or requestedCapabilities.");
        }
        catch (JsonException)
        {
            // Never echo the model's text: it can carry participant data.
            return new(null, null, "The answer is not valid JSON for the agent output schema.");
        }
    }

    /// <summary>
    /// The answer as the evaluation harness measures it (ADR-2634): its outcome, the fields <c>intent</c> and
    /// <c>capability</c> (the first requested capability), every citation, and the intent as narrative.
    /// </summary>
    public static AgentOutput ToEvaluationOutput(ParsedAgentAnswer answer, RunUsage usage)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(usage);
        if (answer.Output is not { } output)
        {
            return new(answer.Outcome ?? AgentOutcome.Abstained, new Dictionary<string, string>(), [], answer.Reason, usage);
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["intent"] = output.Intent };
        if (output.RequestedCapabilities.Count > 0)
        {
            fields["capability"] = output.RequestedCapabilities[0];
        }

        var citations = output.Claims.SelectMany(c => c.Citations ?? []).Distinct(StringComparer.Ordinal).ToList();
        return new(AgentOutcome.Proposed, fields, citations, output.Intent, usage);
    }

    private static string? Declination(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } reason
            ? reason
            : null;

    private static string Unfence(string? text)
    {
        var trimmed = (text ?? string.Empty).Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var firstLine = trimmed.IndexOf('\n', StringComparison.Ordinal);
        var closing = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        return firstLine < 0 || closing <= firstLine ? string.Empty : trimmed[(firstLine + 1)..closing].Trim();
    }
}
