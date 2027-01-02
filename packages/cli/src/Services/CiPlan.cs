using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

using Cadence.Cli.Services.Ci;
using Cadence.Compliance;
using Cadence.ToolingCore.Primitives;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services;

/// <summary>Resolved workflow-derived CI plan snapshot loaded from <c>.github/workflows/ci.yml</c> and local overrides.</summary>
public sealed record CiPlanSnapshot(
    IReadOnlyDictionary<string, string> GitHubOnlyJobs,
    IReadOnlyList<CiContainerScanTarget> ActiveContainerScanTargets,
    IReadOnlyList<CiContainerScanTarget> ContainerScanTargets,
    IReadOnlyList<string> ContainerScanExcludedGlobs,
    IReadOnlyList<string> ContainerScanTriggerGlobs,
    IReadOnlyList<CiJob> Jobs);

/// <summary>
/// Derives the local CI execution plan directly from <c>.github/workflows/ci.yml</c> overlaid with the thin
/// domain-sharded local-only metadata in <c>packages/cli/src/Services/Ci/Overrides/*.json</c>.
/// </summary>
public static class CiPlan
{
    /// <summary>The job key of the container build and Trivy scan job in <c>ci.yml</c>.</summary>
    public const string ContainerSecurityJobKey = "container-security";

    private const string OverridesResourcePrefix = "Cadence.Cli.Services.Ci.Overrides.";
    private static readonly string[] OverridesShardNames =
    [
        "github-only.json",
        "lint-and-quality.json",
        "dotnet-and-db.json",
        "frontend-and-e2e.json",
        "security-and-containers.json",
        "compliance.json",
    ];
    private const string DockerBuildCiText = "docker build";
    private const string TrivyImageCiText = "trivy image";

    private static readonly Lazy<CiPlanSnapshot> DefaultSnapshot = new(LoadDefaultSnapshot);

    /// <summary>
    /// The portable runtime identifier the Native AOT publish targets: this machine's (<c>linux-x64</c> in CI), since
    /// AOT does not cross-compile.
    /// </summary>
    public static string AotRuntimeIdentifier
    {
        get
        {
            string os = "linux";
            if (OperatingSystem.IsWindows()) os = "win";
            else if (OperatingSystem.IsMacOS()) os = "osx";
            return $"{os}-{RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()}";
        }
    }

    /// <summary>Jobs of <c>ci.yml</c> that act on GitHub itself and have no local meaning, with the reason.</summary>
    public static IReadOnlyDictionary<string, string> GitHubOnlyJobs => DefaultSnapshot.Value.GitHubOnlyJobs;

    /// <summary>Active 2+8 runtime container targets scanned by <c>.github/workflows/ci.yml</c> on pushes and default runs.</summary>
    public static IReadOnlyList<CiContainerScanTarget> ActiveContainerScanTargets => DefaultSnapshot.Value.ActiveContainerScanTargets;

    /// <summary>Full container matrix targets scanned by <c>.github/workflows/nightly-assurance.yml</c> (and targeted by <c>ci.yml</c> when modified).</summary>
    public static IReadOnlyList<CiContainerScanTarget> ContainerScanTargets => DefaultSnapshot.Value.ContainerScanTargets;

    /// <summary>File globs in <c>.github/workflows/ci.yml</c> (<c>classify</c>) explicitly excluded from <c>container_scan=true</c>.</summary>
    public static IReadOnlyList<string> ContainerScanExcludedGlobs => DefaultSnapshot.Value.ContainerScanExcludedGlobs;

    /// <summary>File globs in <c>.github/workflows/ci.yml</c> (<c>classify</c>) that set <c>container_scan=true</c> on pull requests and merge-group runs.</summary>
    public static IReadOnlyList<string> ContainerScanTriggerGlobs => DefaultSnapshot.Value.ContainerScanTriggerGlobs;

    /// <summary>The jobs, in the order <c>cadence ci</c> runs them.</summary>
    public static IReadOnlyList<CiJob> Jobs => DefaultSnapshot.Value.Jobs;

    /// <summary>
    /// Loads and deterministically merges all embedded override shards under
    /// <c>packages/cli/src/Services/Ci/Overrides/*.json</c> using source-generated <see cref="System.Text.Json"/>,
    /// failing closed on missing shards, orphan embedded resources, or duplicate keys.
    /// </summary>
    public static CiLocalOverrides LoadEmbeddedOverrides()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var expectedResources = OverridesShardNames
            .Select(name => OverridesResourcePrefix + name)
            .ToArray();
        var actualResources = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(OverridesResourcePrefix, StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        var orphanResources = actualResources.Except(expectedResources, StringComparer.Ordinal).ToArray();
        if (orphanResources.Length > 0)
        {
            throw new InvalidOperationException(
                $"Unregistered CI override embedded resource(s): {string.Join(", ", orphanResources)}.");
        }

        var shards = new List<(string SourceName, CiLocalOverrides Shard)>(expectedResources.Length);
        foreach (string resourceName in expectedResources)
        {
            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' was not found.");
            var shard = JsonSerializer.Deserialize(stream, CiLocalOverridesJsonContext.Default.CiLocalOverrides)
                ?? throw new InvalidOperationException($"Failed to deserialize '{resourceName}'.");
            shards.Add((resourceName, shard));
        }

        return MergeOverrideShards(shards);
    }

    /// <summary>
    /// Merges multiple <see cref="CiLocalOverrides"/> shards into one overlay, failing closed if any key in
    /// <c>GitHubOnlyJobs</c>, <c>Jobs</c>, or <c>Steps</c> appears in more than one shard.
    /// </summary>
    public static CiLocalOverrides MergeOverrideShards(IEnumerable<(string SourceName, CiLocalOverrides Shard)> shards)
    {
        var gitHubOnly = new Dictionary<string, string>(StringComparer.Ordinal);
        var jobs = new Dictionary<string, CiJobOverride>(StringComparer.Ordinal);
        var steps = new Dictionary<string, CiStepOverride>(StringComparer.Ordinal);

        foreach (var (sourceName, shard) in shards)
        {
            foreach (var (key, value) in shard.GitHubOnlyJobs)
            {
                if (!gitHubOnly.TryAdd(key, value))
                {
                    throw new InvalidOperationException($"Duplicate GitHubOnlyJob override '{key}' found in '{sourceName}'.");
                }
            }

            foreach (var (key, value) in shard.Jobs)
            {
                if (!jobs.TryAdd(key, value))
                {
                    throw new InvalidOperationException($"Duplicate Job override '{key}' found in '{sourceName}'.");
                }
            }

            foreach (var (key, value) in shard.Steps)
            {
                if (!steps.TryAdd(key, value))
                {
                    throw new InvalidOperationException($"Duplicate Step override '{key}' found in '{sourceName}'.");
                }
            }
        }

        return new CiLocalOverrides
        {
            GitHubOnlyJobs = gitHubOnly,
            Jobs = jobs,
            Steps = steps,
        };
    }

    /// <summary>
    /// Builds a <see cref="CiPlanSnapshot"/> from raw workflow YAML lines and a <see cref="CiLocalOverrides"/> overlay.
    /// Fails closed if any override references a job or step not present in the workflow.
    /// </summary>
    public static CiPlanSnapshot LoadFromWorkflowLines(
        string[] workflowLines,
        CiLocalOverrides overrides,
        Func<string, string[]?>? auxiliaryFileResolver = null)
    {
        var workflowJobs = CiWorkflowParser.ParseWorkflow(workflowLines);
        var activeTargets = CiWorkflowParser.ParseActiveContainerScanTargets(workflowLines)
            .Select(t => new CiContainerScanTarget(t.Target, t.Context, t.Dockerfile, t.AppName))
            .ToList();
        var allTargets = CiWorkflowParser.ParseAllContainerScanTargets(workflowLines, auxiliaryFileResolver)
            .Select(t => new CiContainerScanTarget(t.Target, t.Context, t.Dockerfile, t.AppName))
            .ToList();
        var excludedGlobs = CiWorkflowParser.ParseContainerScanExcludedGlobs(workflowLines, auxiliaryFileResolver);
        var triggerGlobs = CiWorkflowParser.ParseContainerScanTriggerGlobs(workflowLines, auxiliaryFileResolver);

        var workflowJobByKey = workflowJobs.ToDictionary(j => j.Key, StringComparer.Ordinal);
        ValidateOverridesAgainstWorkflow(workflowJobByKey, overrides);

        var localWorkflowJobs = workflowJobs
            .Where(j => !overrides.GitHubOnlyJobs.ContainsKey(j.Key))
            .ToList();
        var orderedWorkflowJobs = OrderJobsTopologically(localWorkflowJobs, overrides.GitHubOnlyJobs);

        var builtJobs = new List<CiJob>(orderedWorkflowJobs.Count);
        foreach (var wfJob in orderedWorkflowJobs)
        {
            overrides.Jobs.TryGetValue(wfJob.Key, out var jobOverride);
            var steps = BuildSteps(wfJob, overrides, allTargets);
            builtJobs.Add(new CiJob(wfJob.Key, wfJob.Name, steps)
            {
                Needs = wfJob.Needs,
                NeedsStep = jobOverride?.NeedsStep is { Count: > 0 }
                    ? new Dictionary<string, string>(jobOverride.NeedsStep, StringComparer.Ordinal)
                    : new Dictionary<string, string>(),
                OnRequestOnly = jobOverride?.OnRequestOnly,
            });
        }

        return new CiPlanSnapshot(
            new Dictionary<string, string>(overrides.GitHubOnlyJobs, StringComparer.Ordinal),
            activeTargets,
            allTargets,
            excludedGlobs,
            triggerGlobs,
            builtJobs);
    }

    /// <summary>Whether a repository-relative path matches <see cref="ContainerScanTriggerGlobs"/> as bash <c>case</c> evaluates them.</summary>
    public static bool IsContainerScanTrigger(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = path.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        normalized = normalized.TrimStart('/');
        if (normalized.Length == 0)
        {
            return false;
        }

        foreach (string glob in ContainerScanExcludedGlobs)
        {
            if (MatchesBashGlob(normalized, glob))
            {
                return false;
            }
        }

        foreach (string glob in ContainerScanTriggerGlobs)
        {
            if (MatchesBashGlob(normalized, glob))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The jobs to run for the given <c>--job</c> keys, in plan order: every job that is not on request only when none
    /// is given, and each named job's <see cref="CiJob.Needs"/> otherwise.
    /// </summary>
    /// <exception cref="ArgumentException">A key names no job.</exception>
    public static IReadOnlyList<CiJob> Select(IReadOnlyCollection<string> jobKeys)
    {
        if (jobKeys.Count == 0)
        {
            return [.. Jobs.Where(j => j.OnRequestOnly is null)];
        }

        var wanted = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        foreach (var key in jobKeys)
        {
            var job = Jobs.FirstOrDefault(j => j.Key == key)
                ?? throw new ArgumentException(GitHubOnlyJobs.TryGetValue(key, out var why)
                    ? $"Job '{key}' {why}, so it has no local equivalent."
                    : $"Unknown job '{key}'. Jobs: {string.Join(", ", Jobs.Select(j => j.Key))}.");
            if (wanted.Add(job.Key))
            {
                pending.Enqueue(job.Key);
            }
        }

        while (pending.Count > 0)
        {
            string currentKey = pending.Dequeue();
            var current = Jobs.First(j => j.Key == currentKey);
            foreach (string need in current.Needs.Where(need => !GitHubOnlyJobs.ContainsKey(need)))
            {
                if (wanted.Add(need))
                {
                    pending.Enqueue(need);
                }
            }
        }

        return [.. Jobs.Where(j => wanted.Contains(j.Key))];
    }

    private static CiPlanSnapshot LoadDefaultSnapshot()
    {
        string repoRoot = WorkspacePrimitives.FindRepoRoot();
        string workflowPath = Path.Combine(repoRoot, ".github", "workflows", "ci.yml");
        if (!File.Exists(workflowPath))
        {
            throw new FileNotFoundException($"CI workflow file not found at '{workflowPath}'.", workflowPath);
        }

        string[] lines = File.ReadAllLines(workflowPath);
        return LoadFromWorkflowLines(
            lines,
            LoadEmbeddedOverrides(),
            relPath =>
            {
                string fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                return File.Exists(fullPath) ? File.ReadAllLines(fullPath) : null;
            });
    }

    private static void ValidateOverridesAgainstWorkflow(
        IReadOnlyDictionary<string, WorkflowJob> workflowJobByKey,
        CiLocalOverrides overrides)
    {
        foreach (string ghJob in overrides.GitHubOnlyJobs.Keys)
        {
            if (!workflowJobByKey.ContainsKey(ghJob))
            {
                throw new InvalidOperationException($"ci-local-overrides.json lists GitHubOnlyJob '{ghJob}', which does not exist in ci.yml.");
            }
        }

        foreach (string jobKey in overrides.Jobs.Keys)
        {
            if (!workflowJobByKey.ContainsKey(jobKey))
            {
                throw new InvalidOperationException($"ci-local-overrides.json configures job '{jobKey}', which does not exist in ci.yml.");
            }
        }

        foreach (var (stepKey, stepOverride) in overrides.Steps)
        {
            int slash = stepKey.IndexOf('/');
            if (slash <= 0 || slash == stepKey.Length - 1)
            {
                throw new InvalidOperationException($"ci-local-overrides.json step key '{stepKey}' must use 'job/step' format.");
            }

            string jobKey = stepKey[..slash];
            string stepName = stepKey[(slash + 1)..];
            if (!workflowJobByKey.TryGetValue(jobKey, out var wfJob))
            {
                throw new InvalidOperationException($"ci-local-overrides.json step '{stepKey}' references missing job '{jobKey}'.");
            }

            if (!wfJob.Steps.Any(s => string.Equals(s.Name, stepName, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"ci-local-overrides.json step '{stepKey}' references missing step '{stepName}' in job '{jobKey}'.");
            }

            if (stepOverride.InProcessHandler is not null && !CiInProcessHandlers.IsRegistered(stepOverride.InProcessHandler))
            {
                throw new InvalidOperationException($"ci-local-overrides.json step '{stepKey}' references unknown InProcessHandler '{stepOverride.InProcessHandler}'.");
            }
        }
    }

    private static List<WorkflowJob> OrderJobsTopologically(
        IReadOnlyList<WorkflowJob> localJobs,
        IReadOnlyDictionary<string, string> gitHubOnlyJobs)
    {
        var byKey = localJobs.ToDictionary(j => j.Key, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<WorkflowJob>(localJobs.Count);

        void Visit(WorkflowJob job)
        {
            if (!visited.Add(job.Key))
            {
                return;
            }

            foreach (string need in job.Needs)
            {
                if (!gitHubOnlyJobs.ContainsKey(need) && byKey.TryGetValue(need, out var dep))
                {
                    Visit(dep);
                }
            }

            ordered.Add(job);
        }

        foreach (var job in localJobs)
        {
            Visit(job);
        }

        return ordered;
    }

    private static List<CiStep> BuildSteps(
        WorkflowJob wfJob,
        CiLocalOverrides overrides,
        IReadOnlyList<CiContainerScanTarget> containerTargets)
    {
        var steps = new List<CiStep>();
        foreach (var wfStep in wfJob.Steps)
        {
            string stepKey = $"{wfJob.Key}/{wfStep.Name}";
            bool hasOverride = overrides.Steps.TryGetValue(stepKey, out var ov);
            if (wfStep.Run is null && !hasOverride)
            {
                continue;
            }

            bool always = wfStep.If?.Contains("always()", StringComparison.Ordinal) is true;
            var commands = BuildCommands(wfStep, ov, containerTargets);
            var env = ov?.Environment is { Count: > 0 }
                ? ov.Environment.ToDictionary(kv => kv.Key, kv => ExpandTokens(kv.Value), StringComparer.Ordinal)
                : new Dictionary<string, string>();
            var envIfPassed = ov?.EnvironmentIfPassed is { Count: > 0 }
                ? ov.EnvironmentIfPassed.Select(e => new CiEnvironmentIfPassed(e.StepKey, e.Name, e.Value)).ToList()
                : [];
            var cleanDirs = ov?.CleanDirectories is { Count: > 0 }
                ? ov.CleanDirectories.Select(ExpandTokens).ToList()
                : [];
            var restoreFiles = ov?.RestoreFiles is { Count: > 0 }
                ? ov.RestoreFiles.Select(ExpandTokens).ToList()
                : [];

            CiFileSource fileSource = CiFileSource.None;
            if (!string.IsNullOrWhiteSpace(ov?.Files) && !Enum.TryParse(ov.Files, ignoreCase: false, out fileSource))
            {
                throw new InvalidOperationException($"Unknown CiFileSource '{ov.Files}' on step '{stepKey}'.");
            }

            steps.Add(new CiStep(wfJob.Key, wfStep.Name)
            {
                Commands = commands,
                InProcess = ov?.InProcessHandler is not null ? CiInProcessHandlers.Resolve(ov.InProcessHandler) : null,
                InProcessDisplay = ov?.InProcessDisplay is not null ? ExpandTokens(ov.InProcessDisplay) : null,
                InProcessCiText = ov?.InProcessCiText,
                InProcessForwardsBaseRef = ov?.InProcessForwardsBaseRef ?? false,
                Always = always,
                CoveredBy = ov?.CoveredBy,
                RequiredTool = ov?.RequiredTool,
                ToolHint = ov?.ToolHint is not null ? ExpandTokens(ov.ToolHint) : null,
                NotRunLocally = ov?.NotRunLocally,
                NeedsDocker = ov?.NeedsDocker ?? false,
                NeedsPostgres = ov?.NeedsPostgres ?? false,
                ScopedDatabaseTest = ov?.ScopedDatabaseTest ?? false,
                Files = fileSource,
                NoFilesMessage = ov?.NoFilesMessage,
                CleanDirectories = cleanDirs,
                Environment = env,
                EnvironmentIfPassed = envIfPassed,
                RestoreFiles = restoreFiles,
            });
        }

        return steps;
    }

    private static IReadOnlyList<CiCommand> BuildCommands(
        WorkflowStep wfStep,
        CiStepOverride? ov,
        IReadOnlyList<CiContainerScanTarget> containerTargets)
    {
        if (string.Equals(ov?.ExpandContainerTargets, "docker-build", StringComparison.Ordinal))
        {
            return
            [
                .. containerTargets.Select(t => new CiCommand(
                    "docker",
                    string.IsNullOrEmpty(t.AppName)
                        ? ["build", "-t", t.ImageTag, "-f", t.Dockerfile, t.Context]
                        : ["build", "-t", t.ImageTag, "-f", t.Dockerfile, "--target", "runtime", "--build-arg", $"APP_NAME={t.AppName}", t.Context],
                    CiText: DockerBuildCiText)),
            ];
        }

        if (string.Equals(ov?.ExpandContainerTargets, "trivy-image", StringComparison.Ordinal))
        {
            return
            [
                .. containerTargets.Select(t => new CiCommand(
                    "trivy",
                    ["image", "--exit-code", "1", "--ignore-unfixed", "--pkg-types", "os,library", "--severity", "CRITICAL,HIGH", t.ImageTag],
                    CiText: TrivyImageCiText)),
            ];
        }

        if (ov?.Commands is not null)
        {
            return
            [
                .. ov.Commands.Select(c => new CiCommand(
                    c.FileName,
                    [.. c.Arguments.Select(ExpandTokens)],
                    CiText: c.CiText is not null ? ExpandTokens(c.CiText) : null,
                    AllowedExitCodes: c.AllowedExitCodes,
                    ForwardsBaseRef: c.ForwardsBaseRef)),
            ];
        }

        var parsed = CiWorkflowParser.ParseRunCommands(wfStep.Run);
        var commands = new List<CiCommand>(parsed.Count);
        for (int i = 0; i < parsed.Count; i++)
        {
            var cmd = parsed[i];
            string? ciText = string.Equals(cmd.FileName, "pnpm", StringComparison.Ordinal)
                ? string.Join(' ', cmd.Arguments.Prepend("pnpm"))
                : null;
            if (ov?.CommandCiTextOverrides is not null &&
                ov.CommandCiTextOverrides.TryGetValue(i.ToString(System.Globalization.CultureInfo.InvariantCulture), out var customCiText))
            {
                ciText = ExpandTokens(customCiText);
            }

            commands.Add(new CiCommand(cmd.FileName, cmd.Arguments, CiText: ciText, ForwardsBaseRef: cmd.ForwardsBaseRef));
        }

        return commands;
    }

    private static string ExpandTokens(string value) => value
        .Replace("{AOT_RID}", AotRuntimeIdentifier, StringComparison.Ordinal)
        .Replace("{ACTIONLINT_VERSION}", CliLinterGateService.ActionlintVersion, StringComparison.Ordinal)
        .Replace("{HADOLINT_VERSION}", CliLinterGateService.HadolintVersion, StringComparison.Ordinal)
        .Replace("{SHELLCHECK_VERSION}", CliLinterGateService.ShellcheckVersion, StringComparison.Ordinal)
        .Replace("{RTM_RESULTS_DIR}", RtmGeneratorService.DefaultResultsDir, StringComparison.Ordinal)
        .Replace("{GXP_PREVIEW_DIR}", GxpSnapshotPolicy.PreviewDir, StringComparison.Ordinal)
        .Replace("{GXP_SNAPSHOT_ENV}", GxpSnapshotPolicy.SnapshotEnvironmentVariable, StringComparison.Ordinal);

    private static bool MatchesBashGlob(string normalizedPath, string glob)
    {
        if (glob.EndsWith("/**/*.cs", StringComparison.Ordinal))
        {
            string prefix = glob[..^"**/*.cs".Length];
            return normalizedPath.StartsWith(prefix, StringComparison.Ordinal)
                && normalizedPath[prefix.Length..].Contains('/', StringComparison.Ordinal)
                && normalizedPath.EndsWith(".cs", StringComparison.Ordinal);
        }

        if (glob.StartsWith("*/", StringComparison.Ordinal) && glob.EndsWith('*'))
        {
            string middle = glob[1..^1];
            return normalizedPath.Contains(middle, StringComparison.Ordinal);
        }

        if (glob.StartsWith('*'))
        {
            return normalizedPath.EndsWith(glob[1..], StringComparison.Ordinal);
        }

        if (glob.EndsWith('*'))
        {
            return normalizedPath.StartsWith(glob[..^1], StringComparison.Ordinal);
        }

        int starIndex = glob.IndexOf('*');
        if (starIndex > 0 && starIndex < glob.Length - 1 && glob.IndexOf('*', starIndex + 1) < 0)
        {
            string prefix = glob[..starIndex];
            string suffix = glob[(starIndex + 1)..];
            return normalizedPath.Length >= prefix.Length + suffix.Length
                && normalizedPath.StartsWith(prefix, StringComparison.Ordinal)
                && normalizedPath.EndsWith(suffix, StringComparison.Ordinal);
        }

        return string.Equals(normalizedPath, glob, StringComparison.Ordinal);
    }
}
