using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Cadence.Cli.Services;

/// <summary>
/// Executes the planned <c>cadence preflight</c> checks in order and reports pass/fail/skip outcomes.
/// </summary>
public static class PreflightRunner
{
    /// <summary>Runs every check in <paramref name="plan"/>, stopping early when <see cref="PreflightOptions.FailFast"/> is set.</summary>
    public static IReadOnlyList<PreflightCheckResult> Run(
        PreflightPlan plan,
        PreflightOptions options,
        PreflightEnvironment environment)
    {
        var results = new List<PreflightCheckResult>();

        bool Execute(string name, bool shouldRun, string skipReason, Func<(int ExitCode, string Note)> action)
        {
            if (!shouldRun)
            {
                results.Add(new PreflightCheckResult(name, PreflightOutcome.Skipped, TimeSpan.Zero, skipReason));
                return true;
            }

            var watch = Stopwatch.StartNew();
            var (exitCode, note) = action();
            watch.Stop();

            bool passed = exitCode == 0;
            results.Add(new PreflightCheckResult(
                name,
                passed ? PreflightOutcome.Passed : PreflightOutcome.Failed,
                watch.Elapsed,
                note));
            return passed || !options.FailFast;
        }

        if (!Execute(
                "dotnet-format",
                plan.RunWhitespaceFormat,
                "no C# files changed",
                () => RunWhitespaceFormat(plan, environment)))
        {
            return results;
        }

        bool releaseBuildSucceeded = false;
        if (!Execute(
                "release-build",
                plan.ReleaseBuildTargets.Count > 0,
                "no .NET projects touched",
                () =>
                {
                    var buildResult = RunReleaseBuilds(plan, environment);
                    releaseBuildSucceeded = buildResult.ExitCode == 0;
                    return buildResult;
                }))
        {
            return results;
        }

        if (!Execute(
                "file-size-sentinel",
                plan.RunFileSizeSentinel,
                "skipped",
                () => RunFileSizeSentinel(plan, releaseBuildSucceeded, environment)))
        {
            return results;
        }

        if (!Execute(
                "security",
                plan.RunSecurityAndDeid,
                "skipped",
                () => RunGate(
                    "security",
                    targetFiles: null,
                    baseRef: plan.IsFullScope ? null : plan.EffectiveBaseRef,
                    environment,
                    forceTrackedScope: plan.IsFullScope,
                    includeUntracked: !plan.IsFullScope)))
        {
            return results;
        }

        if (!Execute(
                "deid",
                plan.RunSecurityAndDeid,
                "skipped",
                () => RunGate(
                    "deid",
                    targetFiles: null,
                    baseRef: plan.IsFullScope ? null : plan.EffectiveBaseRef,
                    environment,
                    forceTrackedScope: plan.IsFullScope,
                    includeUntracked: !plan.IsFullScope)))
        {
            return results;
        }

        if (!Execute(
                "prettier",
                plan.RunFrontendChecks && (plan.IsFullScope || plan.FrontendPrettierFiles.Count > 0),
                "no Prettier-governed files touched",
                () => RunGate("prettier", plan.IsFullScope ? null : [.. plan.FrontendPrettierFiles], null, environment)))
        {
            return results;
        }

        if (!Execute(
                "eslint",
                plan.RunFrontendChecks && (plan.IsFullScope || plan.FrontendEslintFiles.Count > 0),
                "no ESLint-governed files touched",
                () => RunGate("eslint", plan.IsFullScope ? null : [.. plan.FrontendEslintFiles], null, environment)))
        {
            return results;
        }

        if (!Execute(
                "typecheck",
                plan.RunFrontendChecks && (plan.IsFullScope || plan.TypecheckFullScope || plan.FrontendTypecheckFiles.Count > 0),
                "no typecheck-governed files touched",
                () => RunGate("typecheck", plan.IsFullScope || plan.TypecheckFullScope ? null : [.. plan.FrontendTypecheckFiles], null, environment)))
        {
            return results;
        }

        if (!Execute(
                "openapi",
                plan.RunOpenApi,
                "no OpenAPI or API files touched",
                () => RunGate("openapi", plan.IsFullScope || plan.OpenApiFullScope ? null : [.. plan.ExistingChangedFiles], null, environment)))
        {
            return results;
        }

        _ = Execute(
            "api-clients",
            plan.RunApiClients,
            "no OpenAPI or API client files touched",
            () => RunGate("api-clients", plan.IsFullScope || plan.ApiClientsFullScope ? null : [.. plan.ExistingChangedFiles], null, environment));

        return results;
    }

    private static (int ExitCode, string Note) RunWhitespaceFormat(PreflightPlan plan, PreflightEnvironment environment)
    {
        bool fullFolderScope = plan.FormatEntireSolution || plan.CSharpFormatFiles.Count == 0;
        List<string> args = fullFolderScope
            ? QualityGates.BuildFolderWhitespaceArgs()
            : QualityGates.BuildFolderWhitespaceArgs(plan.CSharpFormatFiles);

        string display = $"dotnet {string.Join(' ', args)}";
        environment.OnCheckStarting?.Invoke("dotnet-format", display);
        int exitCode = environment.RunProcess("dotnet", args);
        string note;
        if (exitCode != 0)
        {
            note = $"exited {exitCode}";
        }
        else if (fullFolderScope)
        {
            note = PreflightPlanner.SolutionFile;
        }
        else
        {
            note = $"{plan.CSharpFormatFiles.Count} C# file(s)";
        }

        return (exitCode, note);
    }

    private static (int ExitCode, string Note) RunReleaseBuilds(PreflightPlan plan, PreflightEnvironment environment)
    {
        foreach (string target in plan.ReleaseBuildTargets)
        {
            var args = new List<string>
            {
                "build",
                target,
                "-c",
                "Release",
                "-p:RunAnalyzers=true",
                "-p:RunAnalyzersDuringBuild=true",
                "--nologo",
            };

            environment.OnCheckStarting?.Invoke("release-build", $"dotnet {string.Join(' ', args)}");
            int exitCode = environment.RunProcess("dotnet", args);
            if (exitCode != 0)
            {
                return (exitCode, $"{target} exited {exitCode}");
            }
        }

        string summary = plan.ReleaseBuildTargets.Count == 1
            ? plan.ReleaseBuildTargets[0]
            : $"{plan.ReleaseBuildTargets.Count} project(s)";
        return (0, summary);
    }

    private static (int ExitCode, string Note) RunFileSizeSentinel(
        PreflightPlan plan,
        bool releaseBuildSucceeded,
        PreflightEnvironment environment)
    {
        var args = new List<string>
        {
            "test",
            PreflightPlanner.ArchitectureTestsProject,
            "--nologo",
            "-c",
            "Release",
            "--filter",
            PreflightPlanner.FileSizeSentinelFilter,
        };

        bool alreadyBuiltArchTests = releaseBuildSucceeded &&
            plan.ReleaseBuildTargets.Any(static target =>
                string.Equals(target, PreflightPlanner.SolutionFile, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(target, PreflightPlanner.ArchitectureTestsProject, StringComparison.OrdinalIgnoreCase));
        if (alreadyBuiltArchTests)
        {
            args.Add("--no-build");
        }

        environment.OnCheckStarting?.Invoke("file-size-sentinel", $"dotnet {string.Join(' ', args)}");
        int exitCode = environment.RunProcess("dotnet", args);
        return (exitCode, exitCode == 0 ? "PackageFileSizeSentinelTests" : $"exited {exitCode}");
    }

    private static (int ExitCode, string Note) RunGate(
        string gateName,
        string[]? targetFiles,
        string? baseRef,
        PreflightEnvironment environment,
        bool forceTrackedScope = false,
        bool includeUntracked = false)
    {
        string display;
        if (baseRef is not null)
        {
            display = $"cadence check {gateName} --base {baseRef}";
        }
        else if (targetFiles is { Length: > 0 })
        {
            display = $"cadence check {gateName} <{targetFiles.Length} file(s)>";
        }
        else
        {
            display = $"cadence check {gateName}";
        }

        environment.OnCheckStarting?.Invoke(gateName, display);
        int exitCode = environment.RunQualityGate(gateName, targetFiles, baseRef, forceTrackedScope, includeUntracked);
        string note;
        if (exitCode != 0)
        {
            note = $"exited {exitCode}";
        }
        else if (baseRef is not null)
        {
            note = $"--base {baseRef}";
        }
        else if (targetFiles is { Length: > 0 })
        {
            note = $"{targetFiles.Length} file(s)";
        }
        else if (forceTrackedScope)
        {
            note = "all";
        }
        else
        {
            note = "full";
        }

        return (exitCode, note);
    }
}
