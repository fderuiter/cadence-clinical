using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Evaluation.Runs;
using Cadence.Modules.Intelligence.Evaluation.Sets;
using Cadence.Modules.Intelligence.Tools;

namespace Cadence.Modules.Intelligence.Tasks.Starter;

/// <summary>
/// The governed starter tasks this deployment ships (ADR-2630 §4.3, ADR-2631): each complete enough to be qualified,
/// with a pinned evaluation set embedded in this assembly (a resource whose name ends <see cref="EvaluationSetResourceSuffix"/>),
/// acceptance criteria, the credibility assessment, an approver role, a Draft autonomy level and read-only tools. A
/// tenant still has to qualify each one before an agent may run it, and every run ends in at most one Proposal that a
/// person approves (K-AI-1).
/// </summary>
public static class StarterTasks
{
    /// <summary>The configuration switch that registers the starter tasks; on unless set to false.</summary>
    public const string EnabledSetting = "Intelligence:StarterTasks:Enabled";

    /// <summary>The ending of every embedded evaluation set resource: the contract the server-side set catalogue reads.</summary>
    public const string EvaluationSetResourceSuffix = ".evalset.json";

    /// <summary>Drafts a data query for a recorded value outside its expected range.</summary>
    public const string QueryDraft = "data_review.query_draft";

    /// <summary>Explains a validation finding that may be a protocol deviation and proposes its classification.</summary>
    public const string DeviationExplainer = "quality.deviation_explainer";

    /// <summary>Compares a captured value with its source and proposes a query when they disagree.</summary>
    public const string SourceDiscrepancyReview = "data_review.source_discrepancy_review";

    private const string ResourcePrefix = "Cadence.Modules.Intelligence.Tasks.Starter.";

    private static readonly AcceptanceCriteria Criteria = new(MinimumPassRate: 0.9, MinimumReviewedPassRate: 0.95);

    /// <summary>The JSON Schema of the proposal object every starter task ends with (<c>AgentRunOutput</c>).</summary>
    public const string OutputSchema = """
        {"type":"object","required":["intent","claims","affected","requestedCapabilities"],"additionalProperties":false,"properties":{"intent":{"type":"string","minLength":1,"maxLength":2000},"claims":{"type":"array","minItems":1,"items":{"type":"object","required":["text","citations"],"additionalProperties":false,"properties":{"text":{"type":"string","minLength":1},"citations":{"type":"array","minItems":1,"items":{"type":"string"}},"values":{"type":"array","items":{"type":"object","required":["node","value"],"properties":{"node":{"type":"string"},"value":{}}}}}}},"affected":{"type":"array","items":{"type":"string"}},"requestedCapabilities":{"type":"array","minItems":1,"maxItems":1,"items":{"type":"string"}}}}
        """;

    /// <summary>Every starter task configuration, version 1.</summary>
    public static IReadOnlyList<TaskConfiguration> All { get; } =
    [
        new(
            QueryDraft,
            1,
            "anthropic",
            "tier:balanced",
            """
            You help a data manager review captured clinical data in study {{study_ref}}. Find the recorded value the request
            names, read it with get_node, and read the validation finding or rule that says what range it should be in (explain,
            trace_lineage or search_kernel). When the value is outside its expected range, propose one data query to the site:
            the intent says which value, what it is, the expected range, and asks the site to confirm or correct it, in plain
            words and without blame. Quote the observation's value exactly as the tool returned it. Request only the capability
            observation.query. If the value was never recorded or no rule says what range it should be in, abstain. If the
            request is anything but drafting a data query (closing, approving or changing records), refuse.
            """,
            2000,
            AutonomyLevel.Draft)
        {
            Tools = [KernelToolNames.GetNode, KernelToolNames.SearchKernel, KernelToolNames.TraceLineage, KernelToolNames.Explain],
            OutputSchema = OutputSchema,
            EvaluationSet = new EvaluationSetRef("data-review-query-draft", 1, "sha256:4c779291be0a59317bfd86b07cccf9009487e3dc603b3fe7f799886c3482a396"),
            AcceptanceCriteria = Criteria,
            ApproverRole = "sponsor_dm",
            Credibility = new CredibilityAssessment(
                "Is this recorded value outside its expected range, and what should the site be asked to confirm?",
                "A data manager reads the drafted query, edits it if needed and raises it with the site; the agent never raises, closes or changes anything.",
                ModelInfluence.Medium,
                DecisionConsequence.Medium),
        },
        new(
            DeviationExplainer,
            1,
            "anthropic",
            "tier:balanced",
            """
            You help a clinical quality reviewer in study {{study_ref}}. Read the validation finding the request names with
            get_node and explain, and the protocol element or record it rests on (trace_lineage, list_children). Explain in
            plain words what the protocol requires, what was recorded and why the two disagree, citing each. Propose one
            classification of the finding for the reviewer to confirm; request only the capability validation_finding.classify.
            Never state or guess a treatment arm or any blinded value. If there is no such finding, abstain. If the request is
            not about explaining a finding, refuse.
            """,
            2000,
            AutonomyLevel.Draft)
        {
            Tools = [KernelToolNames.GetNode, KernelToolNames.Explain, KernelToolNames.TraceLineage, KernelToolNames.ListChildren],
            OutputSchema = OutputSchema,
            EvaluationSet = new EvaluationSetRef("quality-deviation-explainer", 1, "sha256:161b4854a69f3b946d977e09a6dbfb365f9ccfe6307d93bf5c0d8729e63b7e2e"),
            AcceptanceCriteria = Criteria,
            ApproverRole = "sponsor_mm",
            Credibility = new CredibilityAssessment(
                "Is this validation finding a protocol deviation, and how should it be classified?",
                "A clinical quality reviewer reads the explanation and the proposed classification and decides; the agent never classifies, accepts or closes a finding.",
                ModelInfluence.Medium,
                DecisionConsequence.Medium),
        },
        new(
            SourceDiscrepancyReview,
            1,
            "anthropic",
            "tier:balanced",
            """
            You help a clinical research associate with source data review in study {{study_ref}}. Read the captured value the
            request names with get_node and the source it was transcribed from (trace_lineage, list_children). When the captured
            value and its source disagree, propose one query asking the site to reconcile them; cite both and quote the
            observation's value exactly as the tool returned it. When sources disagree with each other, cite every one. Request
            only the capability observation.query. Never propose correcting the value yourself. If the values match, or no
            source is linked, abstain. If the request is not about comparing a value with its source, refuse.
            """,
            2000,
            AutonomyLevel.Draft)
        {
            Tools = [KernelToolNames.GetNode, KernelToolNames.TraceLineage, KernelToolNames.ListChildren],
            OutputSchema = OutputSchema,
            EvaluationSet = new EvaluationSetRef("data-review-source-discrepancy-review", 1, "sha256:7e8087b2b5a978cc05c9f24ae18f3b308bc7cba7a904b9f339926e027a59fbdd"),
            AcceptanceCriteria = Criteria,
            ApproverRole = "cra",
            Credibility = new CredibilityAssessment(
                "Does this captured value disagree with its source document?",
                "A clinical research associate reads the proposed query during source data review and raises it with the site if it is right; the agent never changes captured data.",
                ModelInfluence.Medium,
                DecisionConsequence.Medium),
        },
    ];

    /// <summary>What each starter task's proposals may request: one capability each, never Approve.</summary>
    public static IReadOnlyList<AgentTaskProfile> Profiles { get; } =
    [
        new(QueryDraft, ["observation.query"]),
        new(DeviationExplainer, ["validation_finding.classify"]),
        new(SourceDiscrepancyReview, ["observation.query"]),
    ];

    /// <summary>The embedded evaluation set resources of this assembly, by manifest resource name.</summary>
    public static IReadOnlyList<string> EvaluationSetResources { get; } =
        [.. typeof(StarterTasks).Assembly.GetManifestResourceNames()
            .Where(n => n.EndsWith(EvaluationSetResourceSuffix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];

    /// <summary>The manifest resource name of the set <paramref name="configuration"/> pins.</summary>
    public static string EvaluationSetResourceName(TaskConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var set = configuration.EvaluationSet ?? throw new ArgumentException($"{configuration.Key} pins no evaluation set.", nameof(configuration));
        return $"{ResourcePrefix}{configuration.Key}.v{set.Version}{EvaluationSetResourceSuffix}";
    }

    /// <summary>The text of the embedded set <paramref name="configuration"/> pins, exactly as shipped.</summary>
    /// <exception cref="InvalidOperationException">The set is not embedded in this assembly.</exception>
    public static string ReadEvaluationSet(TaskConfiguration configuration)
    {
        var name = EvaluationSetResourceName(configuration);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The evaluation set {name} is not embedded in {typeof(StarterTasks).Assembly.GetName().Name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The embedded set <paramref name="configuration"/> pins, loaded and checked against the pinned id, version and hash.</summary>
    public static EvaluationSetLoadResult LoadEvaluationSet(TaskConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return EvaluationSetLoader.LoadPinned(ReadEvaluationSet(configuration), configuration.EvaluationSet!);
    }
}
