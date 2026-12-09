using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Modules.Intelligence.Evaluation;
using Cadence.Modules.Intelligence.Evaluation.Runs;
using Cadence.Modules.Intelligence.Evaluation.Sets;

namespace Cadence.Modules.Intelligence.Domain;

/// <summary>Why a stored evaluation run cannot back a qualification.</summary>
/// <param name="Imported">True when the run was submitted by a client rather than executed by the server.</param>
/// <param name="Reason">What is wrong, for the person qualifying.</param>
public sealed record EvidenceRefusal(bool Imported, string Reason);

/// <summary>Where a stored evaluation run's case results came from (ADR-2634 §4.4).</summary>
public enum EvaluationRunOrigin
{
    /// <summary>
    /// A client ran the harness and submitted the record. The server checked it is internally consistent, but not that
    /// the model answered that way, so it is a record only and never backs a qualification.
    /// </summary>
    Imported = 1,

    /// <summary>The server ran the configuration on its own shipped evaluation set and attested the record it wrote.</summary>
    Server = 2,
}

/// <summary>
/// A stored evaluation run (ADR-2634 §4.4, #5574): the run record a qualification rests on, kept in the module's schema
/// as canonical JSON with its kernel content hash. The server admits a record only when it evaluated a shipped
/// configuration version against exactly its pinned set, criteria and provider, and its metrics and verdict follow
/// from its case results (<see cref="Problems"/>). Only a run the server executed itself (<see cref="EvaluationRunOrigin.Server"/>)
/// whose stored record still hashes to its content hash can back a qualification (<see cref="WhyNotQualifyingEvidence"/>),
/// so a qualification never rests on a caller's word that a run passed. Written only by <c>RecordEvaluationRun</c>, never changed.
/// </summary>
public sealed class EvaluationRun : AggregateRoot<Guid>
{
    private EvaluationRun()
    {
    }

    private EvaluationRun(TenantId tenantId, EvaluationRunRecord record, EvaluationRunOrigin origin)
        : base(IdFor(tenantId, record.RunId))
    {
        TenantId = tenantId;
        Origin = origin;
        RunId = record.RunId;
        TaskKey = record.Configuration.Key;
        TaskVersion = record.Configuration.Version;
        ConfigurationHash = record.Configuration.ContentHash;
        EvaluationSetId = record.Set.SetId;
        EvaluationSetVersion = record.Set.Version;
        EvaluationSetHash = record.Set.ContentHash;
        Provider = record.Provider.Name;
        Model = record.Provider.ModelId;
        Accepted = record.Verdict.Accepted;
        StartedAt = AgentRun.ToStoredPrecision(record.StartedAt);
        CompletedAt = AgentRun.ToStoredPrecision(record.CompletedAt);
        RecordJson = record.ToJson();
        RecordHash = Cadence.Kernel.Trust.ContentHash.Compute(RecordJson);
        SummaryJson = JsonSerializer.Serialize(new EvaluationRunSummary(record.Metrics, record.Verdict), EvaluationJson.Options);
    }

    /// <summary>The tenant the run was recorded in.</summary>
    public TenantId TenantId { get; private set; }

    /// <summary>Whether the server executed the run or a client submitted it.</summary>
    public EvaluationRunOrigin Origin { get; private set; }

    /// <summary>The run's id in the harness.</summary>
    public Guid RunId { get; private set; }

    /// <summary>The task key evaluated.</summary>
    public string TaskKey { get; private set; } = string.Empty;

    /// <summary>The configuration version evaluated.</summary>
    public int TaskVersion { get; private set; }

    /// <summary>The content hash of the configuration evaluated.</summary>
    public string ConfigurationHash { get; private set; } = string.Empty;

    /// <summary>The evaluation set's id.</summary>
    public string EvaluationSetId { get; private set; } = string.Empty;

    /// <summary>The evaluation set's version.</summary>
    public int EvaluationSetVersion { get; private set; }

    /// <summary>The evaluation set's content hash.</summary>
    public string EvaluationSetHash { get; private set; } = string.Empty;

    /// <summary>The provider the run used.</summary>
    public string Provider { get; private set; } = string.Empty;

    /// <summary>The model the run used.</summary>
    public string Model { get; private set; } = string.Empty;

    /// <summary>True when the run met the configuration's acceptance criteria.</summary>
    public bool Accepted { get; private set; }

    /// <summary>When the run started, from the harness's clock.</summary>
    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>When the run ended, from the harness's clock.</summary>
    public DateTimeOffset CompletedAt { get; private set; }

    /// <summary>The run record as canonical JSON, exactly as hashed.</summary>
    public string RecordJson { get; private set; } = "{}";

    /// <summary>The kernel content hash of <see cref="RecordJson"/>, which a qualification binds to.</summary>
    public string RecordHash { get; private set; } = string.Empty;

    /// <summary>The run's metrics and verdict, as JSON.</summary>
    public string SummaryJson { get; private set; } = "{}";

    /// <summary>The stored run's id: one per tenant and run, derived so it can be found without a lookup.</summary>
    public static Guid IdFor(TenantId tenantId, Guid runId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"intelligence.EvaluationRun:{tenantId.Value:D}:{runId:D}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>Stores <paramref name="record"/> as a client-submitted (imported) run.</summary>
    public static EvaluationRun Record(TenantId tenantId, EvaluationRunRecord record) => Record(tenantId, record, EvaluationRunOrigin.Imported);

    /// <summary>
    /// Stores <paramref name="record"/>, which must have no <see cref="Problems"/> against its configuration, with its
    /// <paramref name="origin"/>. A server run carries its <see cref="ServerExecution"/>; an imported one does not.
    /// </summary>
    /// <exception cref="ArgumentException">The record's server execution does not match <paramref name="origin"/>.</exception>
    public static EvaluationRun Record(TenantId tenantId, EvaluationRunRecord record, EvaluationRunOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(record);
        if ((origin == EvaluationRunOrigin.Server) != (record.ServerExecution is not null))
        {
            throw new ArgumentException("Only a server-executed run carries the server's execution statement.", nameof(record));
        }

        return new EvaluationRun(tenantId, record, origin);
    }

    /// <summary>The evidence a qualification records from this run.</summary>
    public EvaluationEvidence Evidence() => new(RunId.ToString("D"), RecordHash, EvaluationSetHash, SummaryJson);

    /// <summary>True when the stored record still hashes to <see cref="RecordHash"/> and agrees with the row it is stored in.</summary>
    public bool ContentHashVerified() => IntegrityProblem() is null;

    /// <summary>
    /// Why the stored row is not intact, or null when it is: the record no longer hashes to <see cref="RecordHash"/>, does
    /// not parse, disagrees with the row's run id, configuration, set or verdict, or its server execution statement does
    /// not match <see cref="Origin"/>.
    /// </summary>
    public string? IntegrityProblem()
    {
        if (!string.Equals(Cadence.Kernel.Trust.ContentHash.Compute(RecordJson), RecordHash, StringComparison.Ordinal))
        {
            return $"Evaluation run {RunId} no longer matches its content hash: the stored record was changed after it was recorded.";
        }

        EvaluationRunRecord record;
        try
        {
            record = EvaluationRunRecord.FromJson(RecordJson);
        }
        catch (JsonException)
        {
            return $"Evaluation run {RunId}'s stored record is not an evaluation run record.";
        }

        if (record.RunId != RunId
            || record.Configuration != new ConfigurationRef(TaskKey, TaskVersion, ConfigurationHash)
            || record.Set != new EvaluationSetRef(EvaluationSetId, EvaluationSetVersion, EvaluationSetHash)
            || record.Verdict.Accepted != Accepted)
        {
            return $"Evaluation run {RunId}'s stored record disagrees with the row it is stored in.";
        }

        return (Origin, record.ServerExecution) switch
        {
            (EvaluationRunOrigin.Server, null) => $"Evaluation run {RunId} is marked server-executed but its record carries no server execution statement.",
            (EvaluationRunOrigin.Server, { } execution) when ServerExecutionProblem(record, execution) is { } problem => problem,
            (EvaluationRunOrigin.Server, _) => null,
            (_, null) => null,
            _ => $"Evaluation run {RunId} is marked imported but its record claims server execution.",
        };
    }

    /// <summary>
    /// Why this stored run cannot back a qualification of <paramref name="configuration"/>, or null when it can: it was
    /// imported rather than executed by this server, its stored record is not intact (<see cref="IntegrityProblem"/>), or
    /// the record, read back, is no longer sound evidence for the configuration (<see cref="Problems"/>), for example a
    /// case outcome or the metrics were edited. Whether it met its criteria is checked separately.
    /// </summary>
    public EvidenceRefusal? WhyNotQualifyingEvidence(TaskConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Origin != EvaluationRunOrigin.Server)
        {
            return new EvidenceRefusal(
                Imported: true,
                $"Evaluation run {RunId} was submitted by a client, not executed by this server. Run the evaluation on the server (POST /api/v1/ai/tasks/{TaskKey}/versions/{TaskVersion}/evaluation-runs/execute) and qualify on that run.");
        }

        if (IntegrityProblem() is { } integrity)
        {
            return new EvidenceRefusal(Imported: false, integrity);
        }

        var record = EvaluationRunRecord.FromJson(RecordJson);
        return Problems(configuration, record) is { Count: > 0 } problems
            ? new EvidenceRefusal(Imported: false, $"Evaluation run {RunId}'s stored record is no longer sound evidence: {string.Join(" ", problems)}")
            : null;
    }

    /// <summary>Why a server execution statement does not fit its record, or null when it does.</summary>
    internal static string? ServerExecutionProblem(EvaluationRunRecord record, ServerExecution execution)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(execution);
        if (!string.Equals(execution.Origin, ServerExecution.ServerOrigin, StringComparison.Ordinal))
        {
            return $"The server execution statement names origin '{execution.Origin}', not '{ServerExecution.ServerOrigin}'.";
        }

        if (string.IsNullOrWhiteSpace(execution.ExecutedBy) || string.IsNullOrWhiteSpace(execution.SetSource) || string.IsNullOrWhiteSpace(execution.Harness))
        {
            return "The server execution statement does not say who ran it, from which set source, or with which harness.";
        }

        if (!string.Equals(execution.ConfigurationHash, record.Configuration.ContentHash, StringComparison.Ordinal)
            || !string.Equals(execution.EvaluationSetHash, record.Set.ContentHash, StringComparison.Ordinal))
        {
            return "The server execution statement names another configuration or set than the record.";
        }

        return execution.ExecutedAt < record.CompletedAt
            ? "The server execution statement is dated before the run ended."
            : null;
    }

    /// <summary>
    /// Every reason <paramref name="record"/> cannot be evidence for <paramref name="configuration"/>: it evaluated
    /// another version or content, another evaluation set, other acceptance criteria or another provider, it has no or
    /// repeated cases, a case is marked passed although a check failed, its times run backwards, judge scores lack the rubric, judge and calibration they count under, or
    /// its metrics or verdict are not what the harness computes from its case results. Empty when it is sound.
    /// </summary>
    public static IReadOnlyList<string> Problems(TaskConfiguration configuration, EvaluationRunRecord record)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(record);
        var problems = new List<string>();
        if (record.RunId == Guid.Empty)
        {
            problems.Add("The run has no id.");
        }

        if (record.Configuration != configuration.Ref)
        {
            problems.Add($"The run evaluated {Describe(record.Configuration)}, not {Describe(configuration.Ref)}.");
        }

        if (record.Set != configuration.EvaluationSet)
        {
            problems.Add(
                $"The run used set {record.Set.SetId} v{record.Set.Version} ({record.Set.ContentHash}), but the configuration pins "
                + (configuration.EvaluationSet is { } pinned ? $"{pinned.SetId} v{pinned.Version} ({pinned.ContentHash})." : "no set."));
        }

        if (record.Criteria != configuration.AcceptanceCriteria)
        {
            problems.Add("The run applied acceptance criteria other than the configuration's.");
        }

        if (!string.Equals(record.Provider.Name, configuration.Provider, StringComparison.Ordinal))
        {
            problems.Add($"The run used provider '{record.Provider.Name}', but the configuration runs on '{configuration.Provider}'.");
        }

        if (record.CompletedAt < record.StartedAt)
        {
            problems.Add("The run ended before it started.");
        }

        if (record.Cases.Count == 0)
        {
            problems.Add("The run has no case results.");
        }

        foreach (var repeated in record.Cases.GroupBy(c => c.CaseId, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            problems.Add($"Case '{repeated.Key}' appears {repeated.Count()} times.");
        }

        foreach (var c in record.Cases.Where(c => c.Passed && (c.Error is not null || c.Checks.Any(k => !k.Passed))))
        {
            problems.Add($"Case '{c.CaseId}' is marked passed but its run failed or a check failed.");
        }

        if (record.Cases.Any(c => c.JudgeScores is { Count: > 0 }) && (record.Rubric is null || record.Judge is null || string.IsNullOrEmpty(record.CalibrationHash)))
        {
            problems.Add("Judge scores count only with the rubric, the judge configuration and the calibration they were calibrated under.");
        }

        if (problems.Count == 0 && configuration.AcceptanceCriteria is { } criteria)
        {
            var metrics = EvaluationHarness.Measure(record.Cases);
            if (Json(metrics) != Json(record.Metrics))
            {
                problems.Add("The run's metrics are not the ones its case results give.");
            }

            if (Json(EvaluationHarness.Decide(criteria, record.Cases, metrics)) != Json(record.Verdict))
            {
                problems.Add("The run's verdict is not the one its case results and the configuration's criteria give.");
            }
        }

        return problems;
    }

    private static string Describe(ConfigurationRef r) => $"{r.Key} v{r.Version} ({r.ContentHash})";

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, EvaluationJson.Options);
}
