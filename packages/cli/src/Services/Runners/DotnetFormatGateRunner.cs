using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Runners;

/// <summary>Runs the <c>dotnet-format</c> (whitespace) and <c>dotnet-format-style</c> (Roslyn style) quality gates.</summary>
public static class DotnetFormatGateRunner
{
    private static readonly string[] FolderWhitespaceExcludes =
    [
        "**/.git/**",
        "**/.cadence/**",
        "**/.claude/**",
        "**/.venv/**",
        "**/venv/**",
        "**/.vs/**",
        "**/bin/**",
        "**/obj/**",
        "**/node_modules/**",
        "**/dist/**",
        "**/build/**",
        "**/coverage/**",
        "**/TestResults/**",
        "**/test-results/**",
        "**/playwright-report/**",
    ];

    public static bool CheckDotnetFormat(GateContext ctx, string subcommand)
    {
        if (ctx.TargetFiles is { Length: 0 })
        {
            return true;
        }

        if (!GateProcessRunner.IsDotnetAvailable())
        {
            Console.WriteLine("[ERROR] .NET SDK ('dotnet') was not found on PATH.");
            return false;
        }

        if (ctx.PreCommit || ctx.TargetFiles is not null)
        {
            var rawFiles = ctx.PreCommit && ctx.TargetFiles is null
                ? PreCommitOpenApiService.GetStagedFiles(ctx.RepoRoot)
                : (IReadOnlyList<string>)ctx.TargetFiles!;
            if (rawFiles.Count == 0)
            {
                return true;
            }

            var reader = GitIndexReader.ResolvePreCommitReader(ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader, out var ownedReader);
            using (ownedReader)
            {
                var csFiles = rawFiles
                    .Select(f => GitIndexReader.TryNormalizeRelativePath(ctx.RepoRoot, f))
                    .Where(f => !string.IsNullOrEmpty(f) && f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    .Select(f => f!)
                    .Where(f => reader is { HasAuthoritativeIndex: true }
                        ? reader.FileExists(f)
                        : File.Exists(Path.Combine(ctx.RepoRoot, f)))
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToList();

                if (csFiles.Count == 0)
                {
                    return true;
                }

                if (string.Equals(subcommand, "whitespace", StringComparison.Ordinal))
                {
                    if (reader is { HasAuthoritativeIndex: true })
                    {
                        var materializePaths = new List<string>(csFiles);
                        materializePaths.AddRange(reader.Paths.Where(IsEditorConfigPath));

                        using var stagedWorkspace = reader.Materialize(materializePaths);
                        var stagedWhitespaceArgs = new List<string> { "format", "whitespace", ".", "--folder", "--verify-no-changes", "--include" };
                        stagedWhitespaceArgs.AddRange(csFiles);
                        return GateProcessRunner.RunProcess(stagedWorkspace.RootPath, "dotnet", [.. stagedWhitespaceArgs]) == 0;
                    }

                    var whitespaceArgs = new List<string> { "format", "whitespace", ".", "--folder", "--verify-no-changes", "--include" };
                    whitespaceArgs.AddRange(csFiles);
                    return GateProcessRunner.RunProcess(ctx.RepoRoot, "dotnet", [.. whitespaceArgs]) == 0;
                }

                var groups = csFiles.GroupBy(f => PreCommitOpenApiService.FindNearestCsproj(ctx.RepoRoot, f), StringComparer.Ordinal).ToList();
                if (ctx.PreCommit && reader is { HasAuthoritativeIndex: true })
                {
                    List<string> overlappingUnstaged = groups.Any(g => g.Key is null)
                        ? GitIndexReader.GetOverlappingUnstagedPaths(ctx.RepoRoot, GitIndexReader.IsMsBuildInputPath)
                        : GitIndexReader.GetOverlappingUnstagedProjectClosurePaths(
                            ctx.RepoRoot,
                            groups.Select(g => g.Key!),
                            reader);
                    if (overlappingUnstaged.Count > 0)
                    {
                        string sample = string.Join(", ", overlappingUnstaged.Take(5));
                        Console.WriteLine($"[ERROR] Unstaged or untracked working-tree edits overlap MSBuild inputs ({sample}). Stage or stash them before committing so 'dotnet format {subcommand}' can verify the exact staged snapshot.");
                        return false;
                    }
                }

                if (!ctx.PreCommit && groups.Count >= 3 && File.Exists(Path.Combine(ctx.RepoRoot, "Cadence.slnx")))
                {
                    var slnArgs = new List<string> { "format", subcommand, "Cadence.slnx", "--verify-no-changes", "--no-restore", "--include" };
                    slnArgs.AddRange(csFiles);
                    return GateProcessRunner.RunProcess(ctx.RepoRoot, "dotnet", [.. slnArgs]) == 0;
                }

                foreach (var group in groups)
                {
                    string workspace = group.Key ?? "Cadence.slnx";
                    var args = new List<string> { "format", subcommand, workspace, "--verify-no-changes", "--no-restore", "--include" };
                    args.AddRange(group);
                    if (GateProcessRunner.RunProcess(ctx.RepoRoot, "dotnet", [.. args]) != 0)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        if (string.Equals(subcommand, "whitespace", StringComparison.Ordinal))
        {
            var folderArgs = new List<string>(FolderWhitespaceExcludes.Length + 6)
            {
                "format",
                "whitespace",
                ".",
                "--folder",
                "--verify-no-changes",
                "--exclude",
            };
            folderArgs.AddRange(FolderWhitespaceExcludes);
            return GateProcessRunner.RunProcess(ctx.RepoRoot, "dotnet", [.. folderArgs]) == 0;
        }

        return GateProcessRunner.RunProcess(ctx.RepoRoot, "dotnet", "format", subcommand, "Cadence.slnx", "--verify-no-changes", "--no-restore") == 0;
    }

    private static bool IsEditorConfigPath(string relativePath)
    {
        string fileName = Path.GetFileName(relativePath);
        return string.Equals(fileName, ".editorconfig", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, ".globalconfig", StringComparison.OrdinalIgnoreCase);
    }
}
