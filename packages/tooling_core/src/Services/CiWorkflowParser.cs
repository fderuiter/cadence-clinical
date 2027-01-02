using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cadence.ToolingCore.Services;

/// <summary>One step parsed from a GitHub Actions workflow job.</summary>
public sealed record WorkflowStep(string Name, string? If, string? Run, string? Uses = null);

/// <summary>One job parsed from a GitHub Actions workflow.</summary>
public sealed record WorkflowJob(
    string Key,
    string Name,
    string? If,
    IReadOnlyList<string> Needs,
    IReadOnlyList<WorkflowStep> Steps);

/// <summary>One container scan matrix target parsed from <c>.github/workflows/ci.yml</c>.</summary>
public sealed record WorkflowContainerScanTarget(string Target, string Context, string Dockerfile, string AppName);

/// <summary>One executable shell command extracted from a workflow step's <c>run:</c> block.</summary>
public sealed record ParsedShellCommand(
    string FileName,
    IReadOnlyList<string> Arguments,
    bool ForwardsBaseRef,
    string RawCommandText);

/// <summary>
/// Reflection-free, Native AOT-safe subset parser for <c>.github/workflows/ci.yml</c> extracting jobs, steps,
/// <c>needs:</c>, <c>if:</c>, <c>run:</c> commands, container scan matrices, and <c>classify</c> trigger globs.
/// </summary>
public static partial class CiWorkflowParser
{
    /// <summary>Reusable GitHub Actions mapped directly to local CLI commands.</summary>
    public static IReadOnlyDictionary<string, string> UsesCommands { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["docker/build-push-action"] = "docker build",
        ["./.github/actions/docker-buildx-cached"] = "docker build",
        ["aquasecurity/trivy-action"] = "trivy image",
    };

    /// <summary>
    /// Parses jobs, names, <c>if</c> conditions, single-line or multiline <c>needs</c>, and each step's
    /// <c>name</c>, <c>if</c>, mapped <c>uses</c>, and <c>run</c> block from two-space-indented GitHub Actions YAML.
    /// </summary>
    public static IReadOnlyList<WorkflowJob> ParseWorkflow(string[] lines)
    {
        var jobs = new List<WorkflowJob>();
        bool inJobs = false;
        string? key = null, name = null, jobIf = null;
        IReadOnlyList<string> needs = [];
        List<WorkflowStep> steps = [];
        string? stepName = null, stepIf = null, stepRun = null, stepUses = null;
        bool inStep = false;
        bool inStepWith = false;
        bool setupNodeInstallsDependencies = true;

        void FlushStep()
        {
            if (inStep && stepName is not null)
            {
                string? effectiveRun = stepRun;
                if (effectiveRun is null && stepUses == "./.github/actions/setup-node-pnpm" && setupNodeInstallsDependencies)
                {
                    effectiveRun = "pnpm install --frozen-lockfile";
                }

                steps.Add(new WorkflowStep(stepName, stepIf, effectiveRun, stepUses));
            }

            inStep = false;
            inStepWith = false;
            setupNodeInstallsDependencies = true;
            stepName = stepIf = stepRun = stepUses = null;
        }

        void FlushJob()
        {
            FlushStep();
            if (key is not null)
            {
                jobs.Add(new WorkflowJob(key, name ?? key, jobIf, needs, steps));
            }

            name = null;
            jobIf = null;
            needs = [];
            steps = [];
        }

        int i = 0;
        while (i < lines.Length)
        {
            string line = lines[i++];
            if (line == "jobs:")
            {
                inJobs = true;
            }
            else if (!inJobs)
            {
                // Triggers and top-level permissions above 'jobs:' are not needed.
            }
            else if (TryMatch(JobKeyRegex(), line, out var jobKey))
            {
                FlushJob();
                key = jobKey;
            }
            else if (key is null)
            {
                // Nothing before the first job key.
            }
            else if (!inStep && TryMatch(JobNameRegex(), line, out var jobName))
            {
                name = Unquote(jobName);
            }
            else if (!inStep && TryMatch(JobIfRegex(), line, out var condition))
            {
                jobIf = ParseScalarOrFolded(condition, lines, ref i, "      ");
            }
            else if (!inStep && TryMatch(JobNeedsRegex(), line, out var rawNeeds))
            {
                needs = ParseNeeds(rawNeeds, lines, ref i);
            }
            else if (TryMatch(StepItemRegex(), line, out var firstKey))
            {
                FlushStep();
                inStep = true;
                if (TryMatch(InlineStepNameRegex(), firstKey, out var dashName))
                {
                    stepName = Unquote(dashName);
                }
                else if (TryMatch(InlineStepUsesRegex(), firstKey, out var dashAction))
                {
                    stepUses = dashAction;
                    if (UsesCommands.TryGetValue(dashAction, out var mappedRun))
                    {
                        stepRun = mappedRun;
                    }
                }
            }
            else if (!inStep)
            {
                // Job settings other than name, if, and needs.
            }
            else if (TryMatch(NestedStepNameRegex(), line, out var nestedName))
            {
                inStepWith = false;
                stepName = Unquote(nestedName);
            }
            else if (TryMatch(NestedStepIfRegex(), line, out var stepCondition))
            {
                inStepWith = false;
                stepIf = stepCondition;
            }
            else if (TryMatch(NestedStepUsesRegex(), line, out var action))
            {
                inStepWith = false;
                stepUses = action;
                if (UsesCommands.TryGetValue(action, out var mappedRun))
                {
                    stepRun = mappedRun;
                }
            }
            else if (NestedStepWithRegex().IsMatch(line))
            {
                inStepWith = true;
            }
            else if (inStepWith && TryMatch(InstallDependenciesRegex(), line, out var installDependencies))
            {
                if (string.Equals(Unquote(StripInlineComment(installDependencies)), "false", StringComparison.OrdinalIgnoreCase))
                {
                    setupNodeInstallsDependencies = false;
                }
            }
            else if (TryMatch(NestedStepRunRegex(), line, out var run))
            {
                inStepWith = false;
                if (!run.StartsWith('|'))
                {
                    stepRun = run;
                    continue;
                }

                var block = new List<string>();
                while (i < lines.Length && (lines[i].Trim().Length == 0 || lines[i].StartsWith("          ", StringComparison.Ordinal)))
                {
                    block.Add(lines[i].Trim());
                    i++;
                }

                stepRun = string.Join('\n', block);
            }
            else if (NestedStepOtherKeyRegex().IsMatch(line))
            {
                inStepWith = false;
            }
        }

        FlushJob();
        return jobs;
    }

    /// <summary>Parses the default active container scan targets from <c>container-security</c>'s <c>strategy.matrix</c> JSON fallback.</summary>
    public static IReadOnlyList<WorkflowContainerScanTarget> ParseActiveContainerScanTargets(string[] lines)
    {
        bool inContainerJob = false;
        foreach (string line in lines)
        {
            if (line == "  container-security:")
            {
                inContainerJob = true;
                continue;
            }

            if (inContainerJob && TryMatch(JobKeyRegex(), line, out _))
            {
                break;
            }

            if (!inContainerJob || !line.Contains("needs.classify.outputs.container_matrix || '", StringComparison.Ordinal))
            {
                continue;
            }

            int start = line.IndexOf('\'');
            int end = line.LastIndexOf('\'');
            if (start < 0 || end <= start)
            {
                break;
            }

            string json = line[(start + 1)..end];
            using var doc = JsonDocument.Parse(json);
            var targets = new List<WorkflowContainerScanTarget>();
            foreach (var item in doc.RootElement.GetProperty("include").EnumerateArray())
            {
                targets.Add(new WorkflowContainerScanTarget(
                    item.GetProperty("target").GetString() ?? string.Empty,
                    item.GetProperty("context").GetString() ?? string.Empty,
                    item.GetProperty("dockerfile").GetString() ?? string.Empty,
                    item.GetProperty("app_name").GetString() ?? string.Empty));
            }

            return targets;
        }

        return [];
    }

    /// <summary>Parses the full ordered container scan target list from <c>classify</c>'s <c>ORDERED_TARGETS=(...)</c> array.</summary>
    public static IReadOnlyList<WorkflowContainerScanTarget> ParseAllContainerScanTargets(string[] lines) =>
        ParseAllContainerScanTargets(lines, auxiliaryFileResolver: null);

    /// <summary>
    /// Parses the full ordered container scan target list from <c>classify</c>'s <c>ORDERED_TARGETS=(...)</c> array,
    /// resolving delegated <c>scripts/ci/*.sh</c> scripts via <paramref name="auxiliaryFileResolver"/> when present.
    /// </summary>
    public static IReadOnlyList<WorkflowContainerScanTarget> ParseAllContainerScanTargets(
        string[] lines,
        Func<string, string[]?>? auxiliaryFileResolver)
    {
        string[] sourceLines = ResolveClassifySourceLines(lines, auxiliaryFileResolver);
        int start = Array.FindIndex(sourceLines, l => l.Trim() == "ORDERED_TARGETS=(");
        if (start < 0)
        {
            return [];
        }

        var names = new List<string>();
        for (int i = start + 1; i < sourceLines.Length; i++)
        {
            string trimmed = sourceLines[i].Trim();
            if (trimmed == ")")
            {
                break;
            }

            names.AddRange(trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        return names.Select(MapContainerScanTarget).ToList();
    }

    /// <summary>Parses the <c>case "$file" in</c> glob list that explicitly excludes paths from <c>container_scan=true</c> in <c>classify</c>.</summary>
    public static IReadOnlyList<string> ParseContainerScanExcludedGlobs(string[] lines) =>
        ParseContainerScanExcludedGlobs(lines, auxiliaryFileResolver: null);

    /// <summary>
    /// Parses the <c>case "$file" in</c> glob list that explicitly excludes paths from <c>container_scan=true</c> in
    /// <c>classify</c>, resolving delegated <c>scripts/ci/*.sh</c> scripts via <paramref name="auxiliaryFileResolver"/> when present.
    /// </summary>
    public static IReadOnlyList<string> ParseContainerScanExcludedGlobs(
        string[] lines,
        Func<string, string[]?>? auxiliaryFileResolver)
    {
        string[] sourceLines = ResolveClassifySourceLines(lines, auxiliaryFileResolver);
        int marker = Array.FindIndex(sourceLines, l => l.Contains("Container/dependency trigger file:", StringComparison.Ordinal));
        if (marker <= 2)
        {
            return [];
        }

        // Walk backwards from the trigger pattern line to find any preceding no-op exclusion arm (`...)\n;;`) inside the same `case "$file" in` block.
        var excluded = new List<string>();
        for (int i = marker - 2; i >= 0; i--)
        {
            string trimmed = sourceLines[i].Trim();
            if (trimmed == "case \"$file\" in")
            {
                break;
            }

            if (trimmed == ";;" && i > 0)
            {
                string arm = sourceLines[i - 1].Trim();
                if (arm.EndsWith(')'))
                {
                    excluded.InsertRange(0, arm[..^1].Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                }
            }
        }

        return excluded;
    }

    /// <summary>Parses the <c>case "$file" in</c> glob list that triggers <c>container_scan=true</c> in <c>classify</c>.</summary>
    public static IReadOnlyList<string> ParseContainerScanTriggerGlobs(string[] lines) =>
        ParseContainerScanTriggerGlobs(lines, auxiliaryFileResolver: null);

    /// <summary>
    /// Parses the <c>case "$file" in</c> glob list that triggers <c>container_scan=true</c> in <c>classify</c>,
    /// resolving delegated <c>scripts/ci/*.sh</c> scripts via <paramref name="auxiliaryFileResolver"/> when present.
    /// </summary>
    public static IReadOnlyList<string> ParseContainerScanTriggerGlobs(
        string[] lines,
        Func<string, string[]?>? auxiliaryFileResolver)
    {
        string[] sourceLines = ResolveClassifySourceLines(lines, auxiliaryFileResolver);
        int marker = Array.FindIndex(sourceLines, l => l.Contains("Container/dependency trigger file:", StringComparison.Ordinal));
        if (marker <= 0)
        {
            return [];
        }

        string patternLine = sourceLines[marker - 1].Trim();
        if (patternLine.EndsWith(')'))
        {
            patternLine = patternLine[..^1];
        }

        return [.. patternLine.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    private static string[] ResolveClassifySourceLines(string[] workflowLines, Func<string, string[]?>? auxiliaryFileResolver)
    {
        if (auxiliaryFileResolver is null)
        {
            return workflowLines;
        }

        if (Array.FindIndex(workflowLines, l => l.Trim() == "ORDERED_TARGETS=(" || l.Contains("Container/dependency trigger file:", StringComparison.Ordinal)) >= 0)
        {
            return workflowLines;
        }

        foreach (string line in workflowLines)
        {
            var match = DelegatedClassifyScriptRegex().Match(line);
            if (!match.Success)
            {
                continue;
            }

            string[]? resolved = auxiliaryFileResolver(match.Groups[1].Value);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        return workflowLines;
    }

    private static WorkflowContainerScanTarget MapContainerScanTarget(string target) => target switch
    {
        "sce-python" => new(target, "docker/sce/python", "docker/sce/python/Dockerfile", ""),
        "sce-r" => new(target, "docker/sce/r", "docker/sce/r/Dockerfile", ""),
        _ => new(target, ".", "docker/Dockerfile.dotnet", target),
    };

    private static string ParseScalarOrFolded(string head, string[] lines, ref int index, string indent)
    {
        string trimmed = head.Trim();
        if (trimmed is not ">-" and not ">" and not "|" and not "|-")
        {
            return head;
        }

        var parts = new List<string>();
        while (index < lines.Length && (lines[index].Trim().Length == 0 || lines[index].StartsWith(indent, StringComparison.Ordinal)))
        {
            string part = lines[index++].Trim();
            if (part.Length > 0)
            {
                parts.Add(part);
            }
        }

        return string.Join(' ', parts);
    }

    private static IReadOnlyList<string> ParseNeeds(string rawNeeds, string[] lines, ref int index)
    {
        string value = StripInlineComment(rawNeeds).Trim();
        if (value.Length == 0 && index < lines.Length && lines[index].TrimStart().StartsWith('['))
        {
            value = StripInlineComment(lines[index++]).Trim();
        }

        if (value.StartsWith('['))
        {
            var buffer = new List<string> { value };
            while (!value.Contains(']') && index < lines.Length)
            {
                value = StripInlineComment(lines[index++]).Trim();
                buffer.Add(value);
            }

            string joined = string.Join(' ', buffer);
            int open = joined.IndexOf('[');
            int close = joined.LastIndexOf(']');
            string inner = open >= 0 && close > open ? joined[(open + 1)..close] : joined.Trim('[', ']');
            return [.. inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Unquote)];
        }

        if (value.Length == 0)
        {
            var items = new List<string>();
            while (index < lines.Length && TryMatch(NeedsListItemRegex(), lines[index], out var item))
            {
                items.Add(Unquote(StripInlineComment(item)));
                index++;
            }

            return items;
        }

        return [Unquote(value)];
    }

    private static string StripInlineComment(string line)
    {
        int hash = line.IndexOf('#');
        return hash >= 0 ? line[..hash] : line;
    }

    private static bool TryMatch(Regex regex, string input, out string group)
    {
        var match = regex.Match(input);
        group = match.Success ? match.Groups[1].Value : string.Empty;
        return match.Success;
    }

    private static string Unquote(string value) => value.Trim().Trim('"', '\'');

    [GeneratedRegex(@"^  ([A-Za-z0-9_-]+):\s*$")]
    private static partial Regex JobKeyRegex();

    [GeneratedRegex(@"^    name: (.+)$")]
    private static partial Regex JobNameRegex();

    [GeneratedRegex(@"^    if: (.+)$")]
    private static partial Regex JobIfRegex();

    [GeneratedRegex(@"^    needs:\s*(.*)$")]
    private static partial Regex JobNeedsRegex();

    [GeneratedRegex(@"^      - (.*)$")]
    private static partial Regex StepItemRegex();

    [GeneratedRegex(@"^name: (.+)$")]
    private static partial Regex InlineStepNameRegex();

    [GeneratedRegex(@"^uses:\s*([^\s@#]+)")]
    private static partial Regex InlineStepUsesRegex();

    [GeneratedRegex(@"^        name: (.+)$")]
    private static partial Regex NestedStepNameRegex();

    [GeneratedRegex(@"^        if: (.+)$")]
    private static partial Regex NestedStepIfRegex();

    [GeneratedRegex(@"^        uses:\s*([^\s@#]+)")]
    private static partial Regex NestedStepUsesRegex();

    [GeneratedRegex(@"^        with:\s*$")]
    private static partial Regex NestedStepWithRegex();

    [GeneratedRegex(@"^          install-dependencies:\s*(.+)$")]
    private static partial Regex InstallDependenciesRegex();

    [GeneratedRegex(@"^        run: (.*)$")]
    private static partial Regex NestedStepRunRegex();

    [GeneratedRegex(@"^        [A-Za-z0-9_-]+:")]
    private static partial Regex NestedStepOtherKeyRegex();

    [GeneratedRegex(@"^      -\s*(.+)$")]
    private static partial Regex NeedsListItemRegex();

    [GeneratedRegex(@"\bbash\s+(scripts/ci/classify-[A-Za-z0-9._-]+\.sh)\b")]
    private static partial Regex DelegatedClassifyScriptRegex();
}
