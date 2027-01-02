using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Primitives;
using Cadence.ToolingCore.Services;

using FluentAssertions;

namespace Cadence.UnitTests.Packages;

public partial class LocalCiPlanTests
{
    private static readonly IReadOnlyDictionary<string, string> UsesCommands = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Container build and Trivy scan actions map directly to local CLI commands.
        ["docker/build-push-action"] = "docker build",
        ["./.github/actions/docker-buildx-cached"] = "docker build",
        ["aquasecurity/trivy-action"] = "trivy image",
    };

    private static readonly HashSet<string> SetupAndArtifactActions = new(StringComparer.Ordinal)
    {
        "actions/checkout",
        "actions/setup-dotnet",
        "actions/setup-node",
        "./.github/actions/setup-node-pnpm",
        "./.github/actions/setup-dotnet",
        "./.github/actions/fetch-cadence-cli",
        "./.github/actions/dotnet-build-artifact",
        "./.github/actions/download-postgres-shard-evidence",
        "./.github/actions/download-verified-artifact",
        // pnpm is activated via Corepack per ADR-2508 rather than pnpm/action-setup.
        "actions/cache",
        "actions/upload-artifact",
        "actions/download-artifact",
        "docker/setup-buildx-action",
        "github/codeql-action/upload-sarif",
    };

    private static readonly IReadOnlyDictionary<string, string> RootPackageScripts = LoadRootPackageScripts();

    private static readonly IReadOnlyList<WorkflowJob> Workflow = CiWorkflowParser.ParseWorkflow(
        File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml")));

    private static List<string> FindCoveredByViolations(
        IReadOnlyList<CiJob> planJobs,
        IReadOnlyDictionary<string, string> packageScripts)
    {
        var violations = new List<string>();
        var stepsInOrder = planJobs.SelectMany(j => j.Steps.Select(s => (Job: j, Step: s))).ToList();
        var indexByKey = stepsInOrder
            .Select((entry, idx) => (entry.Step.Key, Index: idx))
            .ToDictionary(x => x.Key, x => x.Index, StringComparer.Ordinal);

        for (int idx = 0; idx < stepsInOrder.Count; idx++)
        {
            var (job, step) = stepsInOrder[idx];
            if (step.CoveredBy is null)
            {
                continue;
            }

            if (!indexByKey.TryGetValue(step.CoveredBy, out int coverIdx))
            {
                violations.Add($"'{step.Key}' sets CoveredBy='{step.CoveredBy}', which does not exist in CiPlan.Jobs");
                continue;
            }

            if (coverIdx >= idx)
            {
                violations.Add($"'{step.Key}' sets CoveredBy='{step.CoveredBy}', which does not run earlier");
                continue;
            }

            var (coverJob, coverStep) = stepsInOrder[coverIdx];
            if (coverStep.NotRunLocally is not null)
            {
                violations.Add($"'{step.Key}' cannot be covered by '{coverStep.Key}' because '{coverStep.Key}' has NotRunLocally");
                continue;
            }

            if ((coverJob.OnRequestOnly is not null || coverJob.Key == CiPlan.ContainerSecurityJobKey) && coverJob.Key != job.Key)
            {
                violations.Add($"'{step.Key}' cannot be covered by conditional or on-request job '{coverJob.Key}'");
                continue;
            }

            if (step.InProcess is not null || step.Commands.Count == 0)
            {
                violations.Add($"'{step.Key}' sets CoveredBy='{step.CoveredBy}' without local Commands (or with InProcess)");
                continue;
            }

            foreach (var command in step.Commands)
            {
                if (!IsCommandCoveredByStep(command, coverStep, packageScripts, out string reason))
                {
                    violations.Add($"'{step.Key}' command '{command.Display}' is not covered by '{coverStep.Key}': {reason}");
                }
            }
        }

        return violations;
    }

    private static bool IsCommandCoveredByStep(
        CiCommand command,
        CiStep coverStep,
        IReadOnlyDictionary<string, string> packageScripts,
        out string reason)
    {
        if (coverStep.Commands.Any(c => Normalize(c.MatchText) == Normalize(command.MatchText) && c.ForwardsBaseRef == command.ForwardsBaseRef))
        {
            reason = "";
            return true;
        }

        string commandText = Normalize(command.MatchText);
        if (commandText.StartsWith("pnpm ", StringComparison.Ordinal))
        {
            foreach (var coverCmd in coverStep.Commands)
            {
                string coverText = Normalize(coverCmd.MatchText);
                if (coverText.StartsWith("pnpm ", StringComparison.Ordinal))
                {
                    string scriptName = coverText["pnpm ".Length..].Trim();
                    if (packageScripts.TryGetValue(scriptName, out string? scriptBody))
                    {
                        var chainedCommands = scriptBody
                            .Split("&&", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Select(Normalize);
                        if (chainedCommands.Contains(commandText, StringComparer.Ordinal))
                        {
                            reason = "";
                            return true;
                        }
                    }
                }
            }
        }

        if (TryExtractSingleCheckGate(command, out string? gateName))
        {
            var resolvedGate = ResolveQualityGate(gateName!);
            if (resolvedGate is null)
            {
                reason = $"unknown quality gate '{gateName}'";
                return false;
            }

            foreach (var coverCmd in coverStep.Commands)
            {
                if (!TryExtractFullCheckExclusions(coverCmd, out var excludedGates))
                {
                    continue;
                }

                var resolvedExcluded = new HashSet<string>(StringComparer.Ordinal);
                foreach (string excluded in excludedGates)
                {
                    var excludedGate = ResolveQualityGate(excluded);
                    if (excludedGate is null)
                    {
                        reason = $"covering command '{coverCmd.Display}' excludes unknown gate '{excluded}'";
                        return false;
                    }

                    resolvedExcluded.Add(excludedGate.Name);
                }

                if (resolvedExcluded.Contains(resolvedGate.Name))
                {
                    reason = $"covering command '{coverCmd.Display}' excludes gate '{resolvedGate.Name}'";
                    return false;
                }

                if (command.ForwardsBaseRef && !coverCmd.ForwardsBaseRef)
                {
                    reason = $"covered command forwards --base, but covering command '{coverCmd.Display}' does not";
                    return false;
                }

                reason = "";
                return true;
            }

            reason = $"no full 'cadence check' command in '{coverStep.Key}' covers gate '{resolvedGate.Name}'";
            return false;
        }

        reason = $"no matching command in '{coverStep.Key}'";
        return false;
    }

    private static bool TryExtractSingleCheckGate(CiCommand command, out string? gateName)
    {
        gateName = null;
        var checkArgs = ExtractCliArgumentsAfterCheck(command);
        if (checkArgs is null || checkArgs.Count != 1 || checkArgs[0].StartsWith('-'))
        {
            return false;
        }

        gateName = checkArgs[0];
        return true;
    }

    private static bool TryExtractFullCheckExclusions(CiCommand command, out List<string> excludedGates)
    {
        excludedGates = [];
        var checkArgs = ExtractCliArgumentsAfterCheck(command);
        if (checkArgs is null)
        {
            return false;
        }

        int index = 0;
        while (index < checkArgs.Count)
        {
            if (checkArgs[index] is "--exclude" or "-e" && index + 1 < checkArgs.Count)
            {
                excludedGates.Add(checkArgs[index + 1]);
                index += 2;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<string>? ExtractCliArgumentsAfterCheck(CiCommand command)
    {
        if (command.FileName == "node"
            && command.Arguments.Count >= 2
            && command.Arguments[0] == "scripts/run-cli.js"
            && command.Arguments[1] == "check")
        {
            return [.. command.Arguments.Skip(2)];
        }

        if (command.FileName == "dotnet")
        {
            int separator = -1;
            for (int i = 0; i < command.Arguments.Count; i++)
            {
                if (command.Arguments[i] == "--")
                {
                    separator = i;
                    break;
                }
            }

            if (separator >= 0
                && separator + 1 < command.Arguments.Count
                && command.Arguments[separator + 1] == "check")
            {
                return [.. command.Arguments.Skip(separator + 2)];
            }
        }

        return null;
    }

    private static QualityGate? ResolveQualityGate(string rawName)
    {
        string normalized = rawName.Trim().ToLowerInvariant().Replace('_', '-');
        return QualityGates.All.FirstOrDefault(
            g => g.AllNames.Any(alias => string.Equals(alias, normalized, StringComparison.OrdinalIgnoreCase)));
    }

    private static IReadOnlyDictionary<string, string> LoadRootPackageScripts()
    {
        string packageJsonPath = Path.Combine(RepoRoot(), "package.json");
        var root = JsonNode.Parse(File.ReadAllText(packageJsonPath))!.AsObject();
        var scriptsObj = root["scripts"]!.AsObject();
        var scripts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in scriptsObj)
        {
            if (value is not null)
            {
                scripts[name] = value.GetValue<string>();
            }
        }

        return scripts;
    }

    private static IEnumerable<(CiJob Job, CiStep Step, WorkflowStep WorkflowStep)> PlanStepsWithWorkflowSteps() =>
        CiPlan.Jobs.SelectMany(job => job.Steps.Select(step =>
            (job, step, WorkflowJobFor(job).Steps.Single(s => s.Name == step.Name))));

    private static WorkflowJob WorkflowJobFor(CiJob job) => Workflow.Single(w => w.Key == job.Key);

    /// <summary>Where a shell line stops being the command: <c>||</c>, <c>&amp;&amp;</c>, a pipe or a redirection.</summary>
    [GeneratedRegex(@" (\|\||&&|\||2>|>)")]
    private static partial Regex ShellControl();

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, SolutionManifestParser.DefaultSolutionFileName)))
        {
            dir = Directory.GetParent(dir)?.FullName ?? throw new InvalidOperationException("Cadence.slnx not found above the test output.");
        }

        return dir;
    }

    private static List<string> FindJobsWithUnpopulatedPnpmCache(string workflowFile, string[] lines)
    {
        var violations = new List<string>();
        foreach (var job in CiWorkflowParser.ParseWorkflow(lines))
        {
            if (!JobUsesSetupNodePnpmCache(lines, job.Key))
            {
                continue;
            }

            bool installsPackages = job.Steps.Any(
                s => s.Run?.Contains("pnpm install", StringComparison.Ordinal) is true);
            if (!installsPackages)
            {
                violations.Add($"{workflowFile}:{job.Key}");
            }
        }

        return violations;
    }

    private static bool JobUsesSetupNodePnpmCache(string[] lines, string jobKey)
    {
        foreach (string stepBlock in ExtractJobStepBlocks(lines, jobKey))
        {
            if (stepBlock.Contains("actions/setup-node", StringComparison.Ordinal) &&
                SetupNodePnpmCacheLine().IsMatch(stepBlock))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> ExtractJobStepBlocks(string[] lines, string jobKey)
    {
        string jobHeader = $"  {jobKey}:";
        int start = Array.FindIndex(lines, l => l.TrimEnd() == jobHeader);
        if (start < 0)
        {
            return [];
        }

        var blocks = new List<string>();
        var current = new List<string>();
        for (int i = start + 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (Regex.IsMatch(line, @"^  ([A-Za-z0-9_-]+):\s*$"))
            {
                break;
            }

            if (line.StartsWith("      - ", StringComparison.Ordinal))
            {
                if (current.Count > 0)
                {
                    blocks.Add(string.Join('\n', current));
                    current.Clear();
                }

                current.Add(line);
            }
            else if (current.Count > 0)
            {
                current.Add(line);
            }
        }

        if (current.Count > 0)
        {
            blocks.Add(string.Join('\n', current));
        }

        return blocks;
    }

    [GeneratedRegex(@"(?m)^\s+cache:\s*[""']?pnpm[""']?\s*(?:#.*)?$")]
    private static partial Regex SetupNodePnpmCacheLine();

    private static Dictionary<string, string> RunClassifyScript(params string[] changedFiles)
    {
        string repoRoot = RepoRoot();
        string scriptPath = Path.Combine(repoRoot, "scripts", "ci", "classify-changes.sh");
        File.Exists(scriptPath).Should().BeTrue("the extracted classify script must exist at scripts/ci/classify-changes.sh");

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-classify-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string changedFilesPath = Path.Combine(tempDir, "input_changed_files.txt");
            File.WriteAllLines(changedFilesPath, changedFiles);
            string outputFile = Path.Combine(tempDir, "github_output.txt");
            File.WriteAllText(outputFile, string.Empty);

            var psi = new ProcessStartInfo("bash")
            {
                WorkingDirectory = tempDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.Environment["GITHUB_OUTPUT"] = outputFile;
            psi.Environment["CLASSIFY_CHANGED_FILES_FILE"] = changedFilesPath;
            psi.ArgumentList.Add(scriptPath);

            using var proc = Process.Start(psi)!;
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            proc.ExitCode.Should().Be(0, $"classify script failed for [{string.Join(", ", changedFiles)}]: {stdout}\n{stderr}");

            var outputs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(outputFile))
            {
                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    outputs[line[..eq]] = line[(eq + 1)..];
                }
            }

            return outputs;
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static List<string> ExtractMatrixTargets(string matrixJson)
    {
        var node = JsonNode.Parse(matrixJson)!.AsObject();
        return [.. node["include"]!.AsArray().Select(item => item!["target"]!.GetValue<string>())];
    }
}
