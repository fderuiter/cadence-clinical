using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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

        if (!Execute(
                "release-build",
                plan.ReleaseBuildTargets.Count > 0,
                "no .NET projects touched",
                () => RunReleaseBuilds(plan, environment)))
        {
            return results;
        }

        if (!Execute(
                "file-size-sentinel",
                plan.RunFileSizeSentinel,
                "skipped",
                () => RunFileSizeSentinel(environment)))
        {
            return results;
        }

        if (!Execute(
                "security",
                plan.RunSecurityAndDeid,
                "skipped",
                () => RunGate("security", null, plan.EffectiveBaseRef, environment)))
        {
            return results;
        }

        if (!Execute(
                "deid",
                plan.RunSecurityAndDeid,
                "skipped",
                () => RunGate("deid", null, plan.EffectiveBaseRef, environment)))
        {
            return results;
        }

        if (!Execute(
                "prettier",
                plan.RunFrontendChecks && (plan.IsFullScope || plan.FrontendPrettierFiles.Count > 0),
                "no JS/TS files touched",
                () => RunGate("prettier", plan.IsFullScope ? null : [.. plan.FrontendPrettierFiles], null, environment)))
        {
            return results;
        }

        if (!Execute(
                "eslint",
                plan.RunFrontendChecks && (plan.IsFullScope || plan.FrontendEslintFiles.Count > 0),
                "no JS/TS files touched",
                () => RunGate("eslint", plan.IsFullScope ? null : [.. plan.FrontendEslintFiles], null, environment)))
        {
            return results;
        }

        if (!Execute(
                "typecheck",
                plan.RunFrontendChecks && (plan.IsFullScope || plan.FrontendTypecheckFiles.Count > 0),
                "no JS/TS files touched",
                () => RunGate("typecheck", plan.IsFullScope ? null : [.. plan.FrontendTypecheckFiles], null, environment)))
        {
            return results;
        }

        if (!Execute(
                "openapi",
                plan.RunOpenApi,
                "no OpenAPI or API files touched",
                () => RunGate("openapi", plan.IsFullScope ? null : [.. plan.ChangedFiles], null, environment)))
        {
            return results;
        }

        _ = Execute(
            "api-clients",
            plan.RunApiClients,
            "no OpenAPI or API client files touched",
            () => RunGate("api-clients", plan.IsFullScope ? null : [.. plan.ChangedFiles], null, environment));

        return results;
    }

    private static (int ExitCode, string Note) RunWhitespaceFormat(PreflightPlan plan, PreflightEnvironment environment)
    {
        var args = new List<string>
        {
            "format",
            "whitespace",
            PreflightPlanner.SolutionFile,
            "--no-restore",
            "--verify-no-changes",
        };

        if (!plan.IsFullScope && plan.CSharpFormatFiles.Count > 0)
        {
            args.Add("--include");
            args.AddRange(plan.CSharpFormatFiles);
        }

        string display = $"dotnet {string.Join(' ', args)}";
        environment.OnCheckStarting?.Invoke("dotnet-format", display);
        int exitCode = environment.RunProcess("dotnet", args);
        string note;
        if (exitCode != 0)
        {
            note = $"exited {exitCode}";
        }
        else if (plan.IsFullScope || plan.CSharpFormatFiles.Count == 0)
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
            };

            if (HasProjectAssets(target, environment))
            {
                args.Add("--no-restore");
            }

            args.Add("-p:RunAnalyzers=true");
            args.Add("-p:RunAnalyzersDuringBuild=true");
            args.Add("--nologo");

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

    private static (int ExitCode, string Note) RunFileSizeSentinel(PreflightEnvironment environment)
    {
        var args = new List<string>
        {
            "test",
            PreflightPlanner.ArchitectureTestsProject,
        };

        if (HasProjectAssets(PreflightPlanner.ArchitectureTestsProject, environment))
        {
            args.Add("--no-restore");
        }

        args.Add("--nologo");
        args.Add("--filter");
        args.Add(PreflightPlanner.FileSizeSentinelFilter);

        environment.OnCheckStarting?.Invoke("file-size-sentinel", $"dotnet {string.Join(' ', args)}");
        int exitCode = environment.RunProcess("dotnet", args);
        return (exitCode, exitCode == 0 ? "PackageFileSizeSentinelTests" : $"exited {exitCode}");
    }

    private static (int ExitCode, string Note) RunGate(
        string gateName,
        string[]? targetFiles,
        string? baseRef,
        PreflightEnvironment environment)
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
        int exitCode = environment.RunQualityGate(gateName, targetFiles, baseRef);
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
        else
        {
            note = "full";
        }

        return (exitCode, note);
    }

    private static bool HasProjectAssets(string target, PreflightEnvironment environment)
    {
        if (!target.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string? projectDir = Path.GetDirectoryName(target)?.Replace('\\', '/');
        string assetsRel = string.IsNullOrEmpty(projectDir)
            ? "obj/project.assets.json"
            : $"{projectDir}/obj/project.assets.json";
        return environment.FileExists(assetsRel);
    }
}
