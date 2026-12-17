using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services;

/// <summary>Command-line options for <c>cadence preflight</c>.</summary>
/// <param name="BaseRef">Base Git ref used to scope changed files (default: <c>origin/main</c>).</param>
/// <param name="All">When <c>true</c>, runs full-solution scope across all preflight checks.</param>
/// <param name="FailFast">When <c>true</c>, stops after the first failing preflight check.</param>
public sealed record PreflightOptions(
    string BaseRef = GitRevisionScopeService.DefaultBaseRef,
    bool All = false,
    bool FailFast = false);

/// <summary>Outcome of a single <c>cadence preflight</c> check.</summary>
public enum PreflightOutcome
{
    /// <summary>The check ran and exited 0.</summary>
    Passed,

    /// <summary>The check ran and exited non-zero.</summary>
    Failed,

    /// <summary>The check was skipped because no relevant files changed in the scoped diff.</summary>
    Skipped,
}

/// <summary>Result of one preflight check execution.</summary>
public sealed record PreflightCheckResult(
    string Name,
    PreflightOutcome Outcome,
    TimeSpan Duration,
    string Note);

/// <summary>Result of resolving changed files against a Git base ref for <c>cadence preflight</c>.</summary>
public sealed record PreflightDiffResult(
    bool Succeeded,
    string EffectiveBaseRef,
    IReadOnlyList<string> ChangedFiles,
    string? ErrorMessage = null);

/// <summary>Computed execution plan for <c>cadence preflight</c>.</summary>
public sealed record PreflightPlan(
    string EffectiveBaseRef,
    bool IsFullScope,
    IReadOnlyList<string> ChangedFiles,
    IReadOnlyList<string> ExistingChangedFiles,
    IReadOnlyList<string> CSharpFormatFiles,
    bool RunWhitespaceFormat,
    bool FormatEntireSolution,
    IReadOnlyList<string> ReleaseBuildTargets,
    bool RunFileSizeSentinel,
    bool RunSecurityAndDeid,
    bool RunFrontendChecks,
    IReadOnlyList<string> FrontendPrettierFiles,
    IReadOnlyList<string> FrontendEslintFiles,
    IReadOnlyList<string> FrontendTypecheckFiles,
    bool TypecheckFullScope,
    bool RunOpenApi,
    bool OpenApiFullScope,
    bool RunApiClients,
    bool ApiClientsFullScope);

/// <summary>Executes an in-process <c>cadence check</c> quality gate from <c>cadence preflight</c>.</summary>
public delegate int PreflightQualityGateRunner(
    string gateName,
    string[]? targetFiles,
    string? baseRef,
    bool forceTrackedScope = false,
    bool includeUntracked = false);

/// <summary>Side effects for <c>cadence preflight</c>, replaceable in unit tests.</summary>
public sealed class PreflightEnvironment
{
    /// <summary>Repository root where commands execute.</summary>
    public required string RepoRoot { get; init; }

    /// <summary>Resolves changed files relative to a base Git ref.</summary>
    public required Func<string, PreflightDiffResult> ResolveChangedFiles { get; init; }

    /// <summary>Resolves the nearest owning <c>.csproj</c> relative path(s) for a changed file, or empty if unowned.</summary>
    public required Func<string, IReadOnlyList<string>> FindNearestCsprojs { get; init; }

    /// <summary>
    /// Resolves all projects that transitively reference any of the given <c>.csproj</c> paths via
    /// <c>&lt;ProjectReference&gt;</c>.
    /// </summary>
    public Func<IReadOnlyCollection<string>, IReadOnlyList<string>> FindReverseDependentProjects { get; init; } =
        static _ => [];

    /// <summary>Determines whether changed files affect backend OpenAPI contracts.</summary>
    public required Func<IReadOnlyList<string>, bool> AffectsBackendOpenApi { get; init; }

    /// <summary>Determines whether a changed file affects web API clients.</summary>
    public required Func<string, bool> AffectsApiClients { get; init; }

    /// <summary>Checks whether a relative path exists on disk under <see cref="RepoRoot"/>.</summary>
    public required Func<string, bool> FileExists { get; init; }

    /// <summary>Runs an external process in <see cref="RepoRoot"/> and returns its exit code.</summary>
    public required Func<string, IReadOnlyList<string>, int> RunProcess { get; init; }

    /// <summary>Runs a named <c>cadence check</c> quality gate in-process and returns its exit code.</summary>
    public required PreflightQualityGateRunner RunQualityGate { get; init; }

    /// <summary>Optional callback invoked right before each check runs.</summary>
    public Action<string, string>? OnCheckStarting { get; init; }

    /// <summary>Creates the production environment backed by git, filesystem, child processes, and <see cref="QualityGateOrchestrator"/>.</summary>
    public static PreflightEnvironment Create(string repoRoot, Action<string, string>? onCheckStarting = null) => new()
    {
        RepoRoot = repoRoot,
        ResolveChangedFiles = baseRef => ResolveGitDiff(repoRoot, baseRef),
        FindNearestCsprojs = file => PreCommitOpenApiService.FindNearestCsprojs(repoRoot, file),
        FindReverseDependentProjects = seeds => PreCommitOpenApiService.FindReverseDependentProjects(repoRoot, seeds),
        AffectsBackendOpenApi = files => PreCommitOpenApiService.AnalyzeBackendContractChanges(files, repoRoot).ShouldExport,
        AffectsApiClients = file => ApiClientValidatorService.AffectsApiClients(repoRoot, file),
        FileExists = rel => File.Exists(Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar))),
        RunProcess = (fileName, args) => ExecuteProcess(repoRoot, fileName, args),
        RunQualityGate = (gateName, targetFiles, baseRef, forceTrackedScope, includeUntracked) =>
            QualityGateOrchestrator.RunQualityGates(
                gateName,
                targetFiles: targetFiles,
                repoRoot: repoRoot,
                baseRef: baseRef,
                forceTrackedScope: forceTrackedScope,
                includeUntracked: includeUntracked),
        OnCheckStarting = onCheckStarting,
    };

    private static PreflightDiffResult ResolveGitDiff(string repoRoot, string baseRef)
    {
        string normalizedBase = GitRevisionScopeService.NormalizeBaseRef(baseRef);
        string? compareBase = GitRevisionScopeService.TryResolveCompareBaseWithLocalMainFallback(
            repoRoot,
            normalizedBase,
            out string resolvedLabel);

        if (string.IsNullOrEmpty(compareBase))
        {
            return new PreflightDiffResult(
                Succeeded: false,
                EffectiveBaseRef: normalizedBase,
                ChangedFiles: [],
                ErrorMessage: $"Could not resolve base ref '{normalizedBase}'. Fetch it or pass --base <ref> or --all.");
        }

        var changedFiles = GitRevisionScopeService.CollectChangedFilesSinceCommit(
            repoRoot,
            compareBase,
            includeDeletions: true,
            includeUntracked: true);

        return new PreflightDiffResult(
            Succeeded: true,
            EffectiveBaseRef: resolvedLabel,
            ChangedFiles: changedFiles);
    }

    private static int ExecuteProcess(string workingDirectory, string fileName, IReadOnlyList<string> arguments)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
        };

        if (string.Equals(Path.GetFileNameWithoutExtension(fileName), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
            psi.Environment["UseSharedCompilation"] = "false";
            psi.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
        }

        foreach (string argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                return 1;
            }

            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception ex)
        {
            Console.Error.WriteLine($"[ERROR] Could not start '{fileName}': {ex.Message}");
            return 127;
        }
    }
}
