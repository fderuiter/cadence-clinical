using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.ToolingCore.Primitives;
using Cadence.ToolingCore.Security;

namespace Cadence.ToolingCore.Services;

public static class SecurityAuditorService
{
    public static int AuditSecurity(
        string[]? files = null,
        string? repoRoot = null,
        bool preCommit = false,
        GitIndexReader? indexReader = null,
        string? baseRef = null,
        string? pushBefore = null,
        string? eventName = null,
        string? gitRef = null,
        bool forceTrackedScope = false,
        bool includeUntracked = false)
    {
        repoRoot ??= WorkspacePrimitives.FindRepoRoot();
        Console.WriteLine("Executing hardcoded secret scanner and security audit...");

        if (files is { Length: 0 })
        {
            Console.WriteLine("✔ Security audit passed cleanly (no target files).");
            return 0;
        }

        var reader = GitIndexReader.ResolvePreCommitReader(repoRoot, preCommit, indexReader, out var ownedReader);
        using (ownedReader)
        {
            if (!SecretsBaselineCleanerService.TryLoadShardedBaseline(repoRoot, reader, out var baselineByFile))
            {
                return 1;
            }

            var filesToScan = ResolveFilesToScan(repoRoot, files, preCommit, baseRef, pushBefore, reader, eventName, gitRef, forceTrackedScope, includeUntracked);
            if (filesToScan.Count == 0)
            {
                Console.WriteLine("✔ Security audit passed cleanly (no target files).");
                return 0;
            }

            var rawFindings = SecretScanner.ScanFiles(
                repoRoot,
                reader is not null
                    ? filesToScan
                    : filesToScan.Select(rel => Path.Combine(repoRoot, rel)),
                reader);
            var findings = SecretsBaselineCleanerService.FilterUnbaselinedFindings(rawFindings, baselineByFile);

            foreach (var finding in findings)
            {
                Console.WriteLine($"[SECURITY FINDING] Security Risk ({finding.PatternName}) in '{finding.FilePath}:{finding.LineNumber}'");
            }

            if (findings.Count > 0)
            {
                Console.WriteLine($"\n[ERROR] Found {findings.Count} unbaselined security finding(s). Remove the secret, or mark a reviewed false positive with an inline '# pragma: allowlist secret' comment.");
                return 1;
            }

            Console.WriteLine("✔ Security audit passed cleanly. Zero unbaselined secrets detected.");
            return 0;
        }
    }

    public static List<string> ResolveFilesToScan(
        string repoRoot,
        string[]? targetFiles,
        bool preCommit,
        string? baseRef = null,
        string? pushBefore = null,
        GitIndexReader? reader = null,
        string? eventName = null,
        string? gitRef = null,
        bool forceTrackedScope = false,
        bool includeUntracked = false)
    {
        if (targetFiles is { Length: 0 })
        {
            return [];
        }

        var scope = GitRevisionScopeService.ResolveFileScanScope(
            repoRoot,
            explicitFiles: targetFiles,
            preCommit: preCommit,
            baseRef: baseRef,
            pushBefore: pushBefore,
            eventName: eventName,
            gitRef: gitRef,
            forceTrackedScope: forceTrackedScope,
            includeUntracked: includeUntracked);
        IEnumerable<string> rawCandidates = scope.Kind == GitScopeKind.NonGitDirectory
            ? EnumerateDirectoryFiles(repoRoot)
            : scope.Files;

        var result = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string raw in rawCandidates)
        {
            string? rel = GitIndexReader.TryNormalizeRelativePath(repoRoot, raw);
            if (string.IsNullOrEmpty(rel))
            {
                continue;
            }

            bool exists = reader is { HasAuthoritativeIndex: true }
                ? reader.FileExists(rel)
                : File.Exists(Path.Combine(repoRoot, rel));
            if (!exists)
            {
                continue;
            }

            if (rel.StartsWith(".git/", StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith("node_modules/", StringComparison.OrdinalIgnoreCase) ||
                rel.Contains("/node_modules/", StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith(".venv/", StringComparison.OrdinalIgnoreCase) ||
                rel.Contains("/.venv/", StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith(".cadence/", StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith("baselines/", StringComparison.OrdinalIgnoreCase) ||
                rel.Equals(".secrets.baseline", StringComparison.Ordinal) ||
                SecretsBaselineCleanerService.IsExcludedFile(rel))
            {
                continue;
            }

            result.Add(rel);
        }

        return [.. result];
    }

    private static IEnumerable<string> EnumerateDirectoryFiles(string repoRoot)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        return Directory.EnumerateFiles(repoRoot, "*", options);
    }
}
