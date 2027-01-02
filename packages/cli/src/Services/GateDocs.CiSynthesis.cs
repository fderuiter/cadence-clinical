using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services;

public static partial class GateDocs
{
    public const string CiWorkflowsBeginMarker =
        "<!-- ci-workflows:begin (generated from .github/workflows/*.yml by `pnpm cadence generate-cli-docs`; do not edit) -->";

    public const string CiWorkflowsEndMarker = "<!-- ci-workflows:end -->";

    public const string CiJobsBeginMarker =
        "<!-- ci-jobs:begin (generated from .github/workflows/ci.yml and CiPlan by `pnpm cadence generate-cli-docs`; do not edit) -->";

    public const string CiJobsEndMarker = "<!-- ci-jobs:end -->";

    /// <summary>
    /// Renders the GitHub Actions workflows inventory table from <c>.github/workflows/*.yml</c> for build-time
    /// injection into <c>docs/CI.md</c>.
    /// </summary>
    public static string RenderCiWorkflowsTable(string repoRoot)
    {
        string workflowsDir = Path.Combine(repoRoot, ".github", "workflows");
        if (!Directory.Exists(workflowsDir))
        {
            return string.Empty;
        }

        var files = Directory.EnumerateFiles(workflowsDir, "*.yml", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(workflowsDir, "*.yaml", SearchOption.TopDirectoryOnly))
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .ToList();
        if (files.Count == 0)
        {
            return string.Empty;
        }

        string[] headers = ["Workflow", "Name", "Triggers", "Jobs"];
        var rows = new List<string[]>(files.Count);
        foreach (string file in files)
        {
            string fileName = Path.GetFileName(file);
            string[] lines = File.ReadAllLines(file);
            var (name, triggers, jobs) = ParseWorkflowSummary(lines, fileName);
            rows.Add(
            [
                $"`{fileName}`",
                EscapeVueCell(name),
                triggers.Count == 0 ? "none" : string.Join(", ", triggers.Select(t => $"`{Escape(t)}`")),
                jobs.Count == 0 ? "none" : string.Join(", ", jobs.Select(j => $"`{Escape(j)}`")),
            ]);
        }

        var sb = new StringBuilder();
        sb.Append($"The repository defines {files.Count} GitHub Actions workflows under `.github/workflows/`:\n\n");
        AppendMarkdownTable(sb, headers, rows);
        return sb.ToString();
    }

    /// <summary>
    /// Renders the <c>.github/workflows/ci.yml</c> job inventory table overlaid with <see cref="CiPlan"/> local
    /// execution metadata for build-time injection into <c>docs/CI.md</c>.
    /// </summary>
    public static string RenderCiJobsTable(string repoRoot)
    {
        string ciPath = Path.Combine(repoRoot, ".github", "workflows", "ci.yml");
        if (!File.Exists(ciPath))
        {
            return string.Empty;
        }

        string[] lines = File.ReadAllLines(ciPath);
        var workflowJobs = CiWorkflowParser.ParseWorkflow(lines);
        if (workflowJobs.Count == 0)
        {
            return string.Empty;
        }

        var overrides = CiPlan.LoadEmbeddedOverrides();
        string[] headers = ["Job key", "Display name", "Depends on", "Execution mode"];
        var rows = new List<string[]>(workflowJobs.Count);
        int localCount = 0;
        int githubOnlyCount = 0;

        foreach (var job in workflowJobs)
        {
            string dependsOn = job.Needs.Count == 0
                ? "none"
                : string.Join(", ", job.Needs.Select(n => $"`{Escape(n)}`"));

            string executionMode;
            if (overrides.GitHubOnlyJobs.TryGetValue(job.Key, out string? reason))
            {
                githubOnlyCount++;
                executionMode = $"GitHub-only ({EscapeVueCell(reason)})";
            }
            else if (overrides.Jobs.TryGetValue(job.Key, out var jobOverride)
                     && !string.IsNullOrWhiteSpace(jobOverride.OnRequestOnly))
            {
                localCount++;
                executionMode = $"Local on request (`pnpm cadence ci --job {Escape(job.Key)}`): {EscapeVueCell(jobOverride.OnRequestOnly)}";
            }
            else
            {
                localCount++;
                executionMode = "Local (`pnpm cadence ci`) and GitHub Actions";
            }

            rows.Add(
            [
                $"`{Escape(job.Key)}`",
                EscapeVueCell(job.Name),
                dependsOn,
                executionMode,
            ]);
        }

        var sb = new StringBuilder();
        sb.Append(
            $"`.github/workflows/ci.yml` defines {workflowJobs.Count} jobs " +
            $"({localCount} runnable locally via `pnpm cadence ci`, {githubOnlyCount} GitHub-only):\n\n");
        AppendMarkdownTable(sb, headers, rows);
        return sb.ToString();
    }

    private static (string Name, List<string> Triggers, List<string> Jobs) ParseWorkflowSummary(
        string[] lines,
        string fallbackName)
    {
        string name = fallbackName;
        var triggers = new List<string>();
        var jobs = new List<string>();
        bool inOn = false;
        bool inJobs = false;

        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            int indent = rawLine.Length - rawLine.TrimStart(' ').Length;
            if (indent == 0)
            {
                inOn = false;
                inJobs = false;

                if (trimmed.StartsWith("name:", StringComparison.Ordinal))
                {
                    string value = UnquoteYamlScalar(trimmed["name:".Length..]);
                    if (value.Length > 0)
                    {
                        name = value;
                    }
                }
                else if (trimmed.StartsWith("on:", StringComparison.Ordinal))
                {
                    string remainder = trimmed["on:".Length..].Trim();
                    if (remainder.Length == 0)
                    {
                        inOn = true;
                    }
                    else if (remainder.StartsWith('[') && remainder.EndsWith(']'))
                    {
                        foreach (string item in remainder[1..^1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            string trigger = UnquoteYamlScalar(item);
                            if (trigger.Length > 0 && !triggers.Contains(trigger, StringComparer.Ordinal))
                            {
                                triggers.Add(trigger);
                            }
                        }
                    }
                    else
                    {
                        string trigger = UnquoteYamlScalar(remainder);
                        if (trigger.Length > 0 && !triggers.Contains(trigger, StringComparer.Ordinal))
                        {
                            triggers.Add(trigger);
                        }
                    }
                }
                else if (trimmed == "jobs:" || trimmed.StartsWith("jobs:", StringComparison.Ordinal))
                {
                    inJobs = true;
                }

                continue;
            }

            if (inOn && indent == 2)
            {
                int colon = trimmed.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0)
                {
                    string trigger = UnquoteYamlScalar(trimmed[..colon]);
                    if (trigger.Length > 0 && !triggers.Contains(trigger, StringComparer.Ordinal))
                    {
                        triggers.Add(trigger);
                    }
                }
            }
            else if (inJobs && indent == 2)
            {
                int colon = trimmed.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0)
                {
                    string jobKey = UnquoteYamlScalar(trimmed[..colon]);
                    if (jobKey.Length > 0 && !jobs.Contains(jobKey, StringComparer.Ordinal))
                    {
                        jobs.Add(jobKey);
                    }
                }
            }
        }

        return (name, triggers, jobs);
    }

    private static string UnquoteYamlScalar(string raw)
    {
        string value = raw.Trim();
        int hashIdx = value.IndexOf(" #", StringComparison.Ordinal);
        if (hashIdx >= 0 && !value.StartsWith('"') && !value.StartsWith('\''))
        {
            value = value[..hashIdx].Trim();
        }

        if (value.Length >= 2 &&
            ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
        {
            return value[1..^1];
        }

        return value;
    }

    private static string EscapeVueCell(string cell) =>
        Escape(cell)
            .Replace("{{", "&#123;&#123;", StringComparison.Ordinal)
            .Replace("}}", "&#125;&#125;", StringComparison.Ordinal);

    private static void AppendMarkdownTable(StringBuilder sb, string[] headers, List<string[]> rows)
    {
        int[] widths = new int[headers.Length];
        for (int i = 0; i < headers.Length; i++)
        {
            widths[i] = Math.Max(3, headers[i].Length);
        }

        foreach (var row in rows)
        {
            for (int i = 0; i < headers.Length; i++)
            {
                widths[i] = Math.Max(widths[i], row[i].Length);
            }
        }

        AppendRow(sb, headers, widths);
        AppendRow(sb, widths.Select(w => new string('-', w)).ToArray(), widths);
        foreach (var row in rows)
        {
            AppendRow(sb, row, widths);
        }
    }
}
