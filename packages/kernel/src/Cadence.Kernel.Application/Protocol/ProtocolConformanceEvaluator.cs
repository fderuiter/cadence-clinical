using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Protocol;

/// <summary>
/// Composite structural, reference-integrity, and schedule-rule <see cref="IProtocolConformanceEvaluator"/>
/// parameterized by <see cref="ConformanceContext.ModelRelease"/> (<c>CORE-FEAT-712</c>,
/// <c>ADR-KERNEL-20261209-context-bound-fail-closed-protocol-conformance-gate</c>).
/// </summary>
public sealed partial class ProtocolConformanceEvaluator(IClock clock) : IProtocolConformanceEvaluator
{
    private static readonly string[] SupportedModelPrefixes =
    [
        "USDM-4",
        "USDM-3",
        "CADENCE-DESIGN-1",
    ];

    /// <inheritdoc />
    public Task<ConformanceVerdict> EvaluateAsync(
        TenantId tenantId,
        StudyId studyId,
        string candidateContent,
        string candidateDigest,
        ConformanceContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var now = clock.UtcNow;
        var findings = new List<ConformanceFinding>();

        if (!IsSupportedModelRelease(context.ModelRelease))
        {
            findings.Add(new ConformanceFinding(
                "CORE-CONF-MODEL",
                "Error",
                $"Model release '{context.ModelRelease}' is not supported by this evaluator.",
                "/context/modelRelease"));
            return Task.FromResult(Reject(candidateDigest, context, now, findings, "Unsupported model release."));
        }

        if (string.IsNullOrWhiteSpace(candidateContent))
        {
            findings.Add(new ConformanceFinding("CORE-CONF-001", "Error", "Protocol content must not be empty.", "/"));
            return Task.FromResult(Reject(candidateDigest, context, now, findings, "Empty protocol content."));
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(candidateContent);
        }
        catch (JsonException ex)
        {
            findings.Add(new ConformanceFinding("CORE-CONF-003", "Error", $"Protocol content is not valid JSON: {ex.Message}", ex.Path));
            return Task.FromResult(Reject(candidateDigest, context, now, findings, ex.Message));
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                findings.Add(new ConformanceFinding("CORE-CONF-002", "Error", "Protocol content must be a JSON object.", "/"));
                return Task.FromResult(Reject(candidateDigest, context, now, findings, "Protocol root is not a JSON object."));
            }

            if (root.TryGetProperty("usdmVersion", out _))
            {
                EvaluateUsdmDocument(root, findings);
            }
            else if (root.TryGetProperty("schemaVersion", out var schemaProp) && schemaProp.ValueKind == JsonValueKind.Number)
            {
                EvaluateCadenceProtocolDesign(candidateContent, findings);
            }
            else
            {
                EvaluateCadenceProtocolDesign(candidateContent, findings);
            }
        }

        if (findings.Count > 0)
        {
            return Task.FromResult(Reject(
                candidateDigest,
                context,
                now,
                findings,
                $"Candidate failed conformance with {findings.Count} blocking finding(s)."));
        }

        return Task.FromResult(new ConformanceVerdict(
            candidateDigest,
            context,
            ConformanceVerdictStatus.Acceptable,
            now,
            ExpiresAt: null,
            []));
    }

    /// <summary>Returns true when <paramref name="modelRelease"/> names a supported protocol model release.</summary>
    public static bool IsSupportedModelRelease(string? modelRelease)
    {
        if (string.IsNullOrWhiteSpace(modelRelease))
        {
            return false;
        }

        var trimmed = modelRelease.Trim();
        return SupportedModelPrefixes.Any(prefix => trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private static void EvaluateCadenceProtocolDesign(string candidateContent, List<ConformanceFinding> findings)
    {
        var read = ProtocolDesignDocument.Read(candidateContent);
        if (!read.IsValid || read.Design is null)
        {
            foreach (var problem in read.Problems)
            {
                var ruleId = ClassifyDesignProblem(problem);
                findings.Add(new ConformanceFinding(ruleId, "Error", problem));
            }

            return;
        }

        foreach (var activity in read.Design.PlannedActivities)
        {
            if (activity.Timing is { Day: 0 })
            {
                findings.Add(new ConformanceFinding(
                    "CORE-CONF-SCHED-001",
                    "Error",
                    $"PlannedActivity '{activity.Id}' specifies day 0; clinical study days omit day 0.",
                    $"/plannedActivities/{activity.Id}/timing/day"));
            }
        }
    }

    private static string ClassifyDesignProblem(string problem)
    {
        if (problem.Contains("is not an element of this design", StringComparison.Ordinal)
            || problem.Contains("is of kind", StringComparison.Ordinal))
        {
            return "CORE-CONF-REF";
        }

        if (problem.Contains("timing", StringComparison.OrdinalIgnoreCase)
            || problem.Contains("epoch", StringComparison.OrdinalIgnoreCase))
        {
            return "CORE-CONF-SCHED";
        }

        return "CORE-CONF-STRUCT";
    }

    private static void EvaluateUsdmDocument(JsonElement root, List<ConformanceFinding> findings)
    {
        var usdmVersion = GetString(root, "usdmVersion");
        if (string.IsNullOrWhiteSpace(usdmVersion) || !usdmVersion.StartsWith("4.", StringComparison.Ordinal))
        {
            findings.Add(new ConformanceFinding(
                "CORE-CONF-USDM-001",
                "Error",
                $"usdmVersion '{usdmVersion}' is not supported; expected USDM 4.x.",
                "/usdmVersion"));
            return;
        }

        if (!TryGetObject(root, "study", out var study))
        {
            findings.Add(new ConformanceFinding("CORE-CONF-USDM-002", "Error", "USDM document must contain a 'study' object.", "/study"));
            return;
        }

        var versions = GetArray(study, "versions");
        if (versions.Count == 0)
        {
            findings.Add(new ConformanceFinding("CORE-CONF-USDM-003", "Error", "USDM study must declare at least one version.", "/study/versions"));
            return;
        }

        for (var vIdx = 0; vIdx < versions.Count; vIdx++)
        {
            var version = versions[vIdx];
            var designs = GetArray(version, "studyDesigns");
            if (designs.Count == 0)
            {
                findings.Add(new ConformanceFinding(
                    "CORE-CONF-USDM-004",
                    "Error",
                    "USDM study version must declare at least one studyDesign.",
                    $"/study/versions/{vIdx}/studyDesigns"));
                continue;
            }

            for (var dIdx = 0; dIdx < designs.Count; dIdx++)
            {
                EvaluateUsdmDesign(designs[dIdx], $"/study/versions/{vIdx}/studyDesigns/{dIdx}", findings);
            }
        }
    }

    private static void EvaluateUsdmDesign(JsonElement design, string basePath, List<ConformanceFinding> findings)
    {
        var epochIds = CollectIds(GetArray(design, "epochs"));
        var encounterIds = CollectIds(GetArray(design, "encounters"));
        var activityIds = CollectIds(GetArray(design, "activities"));

        var timelines = GetArray(design, "scheduleTimelines");
        for (var tIdx = 0; tIdx < timelines.Count; tIdx++)
        {
            var timeline = timelines[tIdx];
            var timelinePath = $"{basePath}/scheduleTimelines/{tIdx}";
            var instances = GetArray(timeline, "instances");
            var instanceIds = new HashSet<string>(StringComparer.Ordinal);

            for (var iIdx = 0; iIdx < instances.Count; iIdx++)
            {
                var instance = instances[iIdx];
                var instanceId = GetString(instance, "id") ?? $"#{iIdx}";
                var instancePath = $"{timelinePath}/instances/{iIdx}";
                if (!string.IsNullOrWhiteSpace(GetString(instance, "id")))
                {
                    instanceIds.Add(instanceId);
                }

                if (!string.Equals(GetString(instance, "instanceType"), "ScheduledActivityInstance", StringComparison.Ordinal))
                {
                    continue;
                }

                var epochId = GetString(instance, "epochId");
                if (string.IsNullOrWhiteSpace(epochId))
                {
                    findings.Add(new ConformanceFinding(
                        "CORE-CONF-SCHED-EPOCH",
                        "Error",
                        $"ScheduledActivityInstance '{instanceId}' is missing required epochId.",
                        $"{instancePath}/epochId"));
                }
                else if (epochIds.Count > 0 && !epochIds.Contains(epochId))
                {
                    findings.Add(new ConformanceFinding(
                        "CORE-CONF-REF-EPOCH",
                        "Error",
                        $"ScheduledActivityInstance '{instanceId}' references unknown epochId '{epochId}'.",
                        $"{instancePath}/epochId"));
                }

                var encounterId = GetString(instance, "encounterId");
                if (!string.IsNullOrWhiteSpace(encounterId) && !encounterIds.Contains(encounterId))
                {
                    findings.Add(new ConformanceFinding(
                        "CORE-CONF-REF-ENCOUNTER",
                        "Error",
                        $"ScheduledActivityInstance '{instanceId}' references unknown encounterId '{encounterId}'.",
                        $"{instancePath}/encounterId"));
                }

                foreach (var actId in GetStringArray(instance, "activityIds"))
                {
                    if (!activityIds.Contains(actId))
                    {
                        findings.Add(new ConformanceFinding(
                            "CORE-CONF-REF-ACTIVITY",
                            "Error",
                            $"ScheduledActivityInstance '{instanceId}' references unknown activityId '{actId}'.",
                            $"{instancePath}/activityIds"));
                    }
                }
            }

            EvaluateUsdmTimings(timeline, timelinePath, instanceIds, findings);
        }
    }

    private static void EvaluateUsdmTimings(
        JsonElement timeline,
        string timelinePath,
        HashSet<string> instanceIds,
        List<ConformanceFinding> findings)
    {
        var timings = GetArray(timeline, "timings");
        var resolved = new HashSet<string>(StringComparer.Ordinal);
        var relativeEdges = new List<(string TimingId, string Path, string From, string To)>();

        for (var idx = 0; idx < timings.Count; idx++)
        {
            var timing = timings[idx];
            var timingId = GetString(timing, "id") ?? $"#{idx}";
            var timingPath = $"{timelinePath}/timings/{idx}";
            var from = GetString(timing, "relativeFromScheduledInstanceId");
            var to = GetString(timing, "relativeToScheduledInstanceId");
            var value = GetString(timing, "value");
            var typeDecode = (GetCodeDecode(timing, "type") ?? string.Empty).ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(from) || !instanceIds.Contains(from))
            {
                findings.Add(new ConformanceFinding(
                    "CORE-CONF-SCHED-TIMING-REF",
                    "Error",
                    $"Timing '{timingId}' references unknown relativeFromScheduledInstanceId '{from}'.",
                    $"{timingPath}/relativeFromScheduledInstanceId"));
                continue;
            }

            if (!string.IsNullOrWhiteSpace(to) && !instanceIds.Contains(to))
            {
                findings.Add(new ConformanceFinding(
                    "CORE-CONF-SCHED-TIMING-REF",
                    "Error",
                    $"Timing '{timingId}' references unknown relativeToScheduledInstanceId '{to}'.",
                    $"{timingPath}/relativeToScheduledInstanceId"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(value) || !DurationPattern().IsMatch(value.Trim()))
            {
                findings.Add(new ConformanceFinding(
                    "CORE-CONF-SCHED-DURATION",
                    "Error",
                    $"Timing '{timingId}' has invalid ISO 8601 duration '{value}'.",
                    $"{timingPath}/value"));
                continue;
            }

            if (typeDecode.Contains("FIXED", StringComparison.Ordinal))
            {
                resolved.Add(from);
            }
            else if (typeDecode is "BEFORE" or "AFTER")
            {
                if (string.IsNullOrWhiteSpace(to) || !instanceIds.Contains(to))
                {
                    findings.Add(new ConformanceFinding(
                        "CORE-CONF-SCHED-TIMING-REF",
                        "Error",
                        $"Timing '{timingId}' references unknown relativeToScheduledInstanceId '{to}'.",
                        $"{timingPath}/relativeToScheduledInstanceId"));
                }
                else
                {
                    relativeEdges.Add((timingId, timingPath, from, to));
                }
            }
        }

        var progress = true;
        while (progress)
        {
            progress = false;
            foreach (var edge in relativeEdges)
            {
                if (!resolved.Contains(edge.From) && resolved.Contains(edge.To))
                {
                    resolved.Add(edge.From);
                    progress = true;
                }
                else if (resolved.Contains(edge.From) && !resolved.Contains(edge.To))
                {
                    resolved.Add(edge.To);
                    progress = true;
                }
            }
        }

        foreach (var edge in relativeEdges)
        {
            if (!resolved.Contains(edge.From) || !resolved.Contains(edge.To))
            {
                findings.Add(new ConformanceFinding(
                    "CORE-CONF-SCHED-ANCHOR",
                    "Error",
                    $"Timing '{edge.TimingId}' cannot be resolved to any fixed reference anchor.",
                    edge.Path));
            }
        }
    }

    private static ConformanceVerdict Reject(
        string candidateDigest,
        ConformanceContext context,
        DateTimeOffset now,
        List<ConformanceFinding> findings,
        string summary) =>
        new(candidateDigest, context, ConformanceVerdictStatus.Rejected, now, ExpiresAt: null, findings, summary);

    private static HashSet<string> CollectIds(IReadOnlyList<JsonElement> elements)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in elements)
        {
            if (GetString(element, "id") is { Length: > 0 } id)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    private static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool TryGetObject(JsonElement element, string name, out JsonElement obj)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Object)
        {
            obj = value;
            return true;
        }

        obj = default;
        return false;
    }

    private static IReadOnlyList<JsonElement> GetArray(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray()]
            : [];

    private static IReadOnlyList<string> GetStringArray(JsonElement element, string name) =>
        [.. GetArray(element, name).Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!)];

    private static string? GetCodeDecode(JsonElement element, string name)
    {
        if (!TryGetObject(element, name, out var codeObj))
        {
            return null;
        }

        if (TryGetObject(codeObj, "standardCode", out var std))
        {
            return GetString(std, "decode") ?? GetString(std, "code");
        }

        return GetString(codeObj, "decode") ?? GetString(codeObj, "code");
    }

    [GeneratedRegex(
        @"^P(?:\d+Y)?(?:\d+M)?(?:\d+W)?(?:\d+D)?(?:T(?:\d+H)?(?:\d+M)?(?:\d+(?:\.\d+)?S)?)?$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex DurationPattern();
}
