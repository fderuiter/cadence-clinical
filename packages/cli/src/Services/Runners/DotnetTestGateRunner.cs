using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Compliance;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Runners;

/// <summary>Runs the <c>architecture-tests</c> and <c>unit-tests</c> .NET xUnit quality gates.</summary>
public static class DotnetTestGateRunner
{
    public static bool CheckArchitectureTests(GateContext ctx)
    {
        if (ctx.TargetFiles is { Length: 0 })
        {
            return true;
        }

        if (ctx.PreCommit)
        {
            var files = ctx.TargetFiles is not null
                ? (IEnumerable<string>)ctx.TargetFiles
                : PreCommitOpenApiService.GetStagedFiles(ctx.RepoRoot);
            if (!files.Any(f => AffectsArchitectureTestsGate(ctx.RepoRoot, f)))
            {
                Console.WriteLine("Staged changes touch only documentation or non-test frontend assets. Skipping architecture tests...");
                return true;
            }
        }
        else if (ctx.Files is not null && !ctx.Files.Any(f => AffectsArchitectureTestsGate(ctx.RepoRoot, f)))
        {
            return true;
        }

        return CheckDotnetTestTier(ctx.RepoRoot, CadenceTestTier.Architecture);
    }

    public static bool CheckDotnetTestTier(string repoRoot, CadenceTestTier tier)
    {
        var projects = SolutionTestDiscovery.DiscoverByTiers(repoRoot, tier);
        if (projects.Count == 0)
        {
            Console.WriteLine($"[ERROR] No .NET test projects discovered for tier '{tier}' in Cadence.slnx.");
            return false;
        }

        bool allPassed = true;
        foreach (var project in projects)
        {
            if (!CheckDotnetTestSuite(repoRoot, project.RelativeProjectPath))
            {
                allPassed = false;
            }
        }

        return allPassed;
    }

    public static bool AffectsArchitectureTestsGate(string repoRoot, string file)
    {
        string rel = Path.IsPathRooted(file)
            ? Path.GetRelativePath(repoRoot, file)
            : file;
        string normalized = rel.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        if (string.IsNullOrWhiteSpace(normalized) ||
            normalized.StartsWith("docs/", StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string fileName = Path.GetFileName(normalized);
        if (normalized.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith(".props", StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith(".targets", StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "global.json", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, "BannedSymbols.txt", StringComparison.OrdinalIgnoreCase) ||
            BaselineRatchetService.IsRatchetBaseline(normalized))
        {
            return true;
        }

        return normalized.StartsWith("tests/", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("/tests/", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("/__tests__/", StringComparison.OrdinalIgnoreCase) ||
               fileName.Contains(".spec.", StringComparison.OrdinalIgnoreCase) ||
               fileName.Contains(".test.", StringComparison.OrdinalIgnoreCase);
    }

    public static bool CheckDotnetTestSuite(string repoRoot, string relativeProjectPath)
    {
        if (!GateProcessRunner.IsDotnetAvailable())
        {
            Console.WriteLine("[ERROR] .NET SDK ('dotnet') was not found on PATH.");
            return false;
        }

        string fullProjectPath = Path.Combine(repoRoot, relativeProjectPath);
        if (!File.Exists(fullProjectPath))
        {
            Console.WriteLine($"[ERROR] Required test project '{relativeProjectPath}' was not found.");
            return false;
        }

        string? projectDir = Path.GetDirectoryName(fullProjectPath);
        bool hasAssets = projectDir is not null && File.Exists(Path.Combine(projectDir, "obj", "project.assets.json"));
        string trxDir = Path.Combine(Path.GetTempPath(), $"cadence-gate-trx-{Guid.NewGuid():N}");
        Directory.CreateDirectory(trxDir);
        try
        {
            int exitCode = hasAssets
                ? GateProcessRunner.RunProcess(repoRoot, "dotnet", "test", relativeProjectPath, "--no-restore", "--nologo", "--results-directory", trxDir, "--logger", "trx;LogFileName=gate.trx")
                : GateProcessRunner.RunProcess(repoRoot, "dotnet", "test", relativeProjectPath, "--nologo", "--results-directory", trxDir, "--logger", "trx;LogFileName=gate.trx");
            if (exitCode != 0)
            {
                return false;
            }

            if (!File.Exists(Path.Combine(trxDir, "gate.trx")))
            {
                Console.WriteLine($"[ERROR] Test suite '{relativeProjectPath}' produced no TRX test report (ensure IsTestProject is enabled).");
                return false;
            }

            return true;
        }
        finally
        {
            try
            {
                if (Directory.Exists(trxDir))
                {
                    Directory.Delete(trxDir, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup of temporary TRX directory.
            }
        }
    }
}
