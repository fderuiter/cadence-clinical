using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Spectre.Console;

namespace Cadence.ToolingCore.Services;

public static partial class AdrValidatorService
{
    [GeneratedRegex(@"(?:database|schema|model|migration|persistence|dbcontext|\bdb\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PersistencePathRegex();

    private static readonly HashSet<string> FrontendExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".vue", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".css", ".scss", ".html",
    };

    // Only dependency and toolchain sections of the root manifest count as architectural, so script edits need no ADR.
    private static readonly string[] PackageJsonDependencySections =
    [
        "dependencies", "devDependencies", "peerDependencies", "optionalDependencies",
    ];

    private static readonly string[] PackageJsonToolchainSections =
    [
        "overrides", "resolutions", "pnpm", "engines", "workspaces",
    ];

    // A plain semver range such as "^10.15.0", "~1.2.3" or "18.9.1". Anything else ("catalog:", ">=1", a URL) has no
    // single major version to compare.
    [GeneratedRegex(@"^(?<op>[\^~]?)(?<major>\d+)\.(?<minor>\d+)\.\d+(?:[-+][0-9A-Za-z.+-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainSemverRangeRegex();

    private static bool CheckArchitecturalChangesRequireAdr(
        string repoRoot,
        bool preCommit,
        string? baseRef,
        string? pushBefore,
        string? eventName,
        string? gitRef,
        GitIndexReader? indexReader = null)
    {
        var (changedFiles, adrCandidateFiles, compareBase) = ResolveChangedAndAdrFiles(repoRoot, preCommit, baseRef, pushBefore, eventName, gitRef);
        var architecturalChanges = changedFiles.Where(f => IsArchitecturalFile(f, repoRoot, preCommit, compareBase)).ToList();
        if (architecturalChanges.Count == 0) return true;

        bool newAdrAdded = adrCandidateFiles.Any(f => IsExistingAdrFile(f, repoRoot, preCommit, indexReader));
        if (!newAdrAdded)
        {
            AnsiConsole.MarkupLine("[red]Error: Architectural changes detected, but no corresponding ADR found in docs/adr/<domain>/.[/]");
            AnsiConsole.MarkupLine("Architectural files changed:");
            foreach (var f in architecturalChanges)
            {
                AnsiConsole.MarkupLine($"  - {f}");
            }

            AnsiConsole.MarkupLine("Please scaffold a new ADR with 'pnpm cadence scaffold adr --domain <domain> \"<title>\"'.");
            return false;
        }

        return true;
    }

    private static bool IsExistingAdrFile(string relativePath, string repoRoot, bool preCommit, GitIndexReader? indexReader = null)
    {
        string normalized = relativePath.Replace('\\', '/');
        if (!normalized.StartsWith("docs/adr/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string fileName = Path.GetFileName(normalized);
        if (!FilenameRegex().IsMatch(fileName))
        {
            return false;
        }

        if (preCommit && indexReader is { HasAuthoritativeIndex: true })
        {
            return indexReader.FileExists(normalized);
        }

        if (preCommit && GitRevisionScopeService.ReadFileAtRevision(repoRoot, "", normalized) is not null)
        {
            return true;
        }

        return File.Exists(normalized) || File.Exists(Path.Combine(repoRoot, normalized));
    }

    public static bool IsArchitecturalFile(string filepath, string repoRoot, bool preCommit = false, string? compareBase = null)
    {
        string normalized = filepath.Replace('\\', '/');
        if (normalized.StartsWith("tests/", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("/tests/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("docs/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith(".github/", StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
            (Path.GetFileName(normalized).StartsWith('.') && normalized.EndsWith("ignore", StringComparison.OrdinalIgnoreCase)) ||
            normalized.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(normalized, "package.json", StringComparison.OrdinalIgnoreCase))
        {
            return RootPackageJsonDependenciesChanged(repoRoot, compareBase, preCommit);
        }

        if (normalized.StartsWith("apps/gateway/", StringComparison.OrdinalIgnoreCase)) return true;
        if (normalized.StartsWith("packages/security/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("packages/ui/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalized.StartsWith("apps/web/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("apps/subject-portal/", StringComparison.OrdinalIgnoreCase) ||
            FrontendExtensions.Contains(Path.GetExtension(normalized)))
        {
            return false;
        }

        if ((normalized.StartsWith("apps/", StringComparison.OrdinalIgnoreCase) ||
             normalized.StartsWith("platform/", StringComparison.OrdinalIgnoreCase) ||
             normalized.StartsWith("products/", StringComparison.OrdinalIgnoreCase)) &&
            PersistencePathRegex().IsMatch(normalized))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Whether the root manifest adds, removes or re-sources a package, moves one to another major version, or changes
    /// the toolchain. A minor or patch bump of a package that is already there is routine maintenance and needs no ADR,
    /// so Dependabot's grouped npm pull requests can pass on their own.
    /// </summary>
    public static bool PackageJsonDependenciesChanged(string? before, string? after)
    {
        if (before is null || after is null) return true;

        try
        {
            JsonNode? beforeRoot = JsonNode.Parse(before);
            JsonNode? afterRoot = JsonNode.Parse(after);
            if (beforeRoot is not JsonObject beforeObject || afterRoot is not JsonObject afterObject) return true;

            return PackageJsonToolchainSections.Any(section => !JsonNode.DeepEquals(beforeObject[section], afterObject[section]))
                || PackageJsonDependencySections.Any(section => PackageSetOrMajorChanged(beforeObject[section], afterObject[section]))
                || PackageManagerChanged(beforeObject["packageManager"], afterObject["packageManager"]);
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private static bool PackageSetOrMajorChanged(JsonNode? before, JsonNode? after)
    {
        if (JsonNode.DeepEquals(before, after)) return false;
        if (before is not JsonObject beforePackages || after is not JsonObject afterPackages) return true;
        if (beforePackages.Count != afterPackages.Count) return true;

        return beforePackages.Any(package =>
            !afterPackages.TryGetPropertyValue(package.Key, out JsonNode? afterRange) ||
            !IsSameMajorRange(StringValueOf(package.Value), StringValueOf(afterRange)));
    }

    private static bool PackageManagerChanged(JsonNode? before, JsonNode? after)
    {
        if (JsonNode.DeepEquals(before, after)) return false;

        string[]? beforeParts = StringValueOf(before)?.Split('@');
        string[]? afterParts = StringValueOf(after)?.Split('@');
        return beforeParts is not [var beforeTool, var beforeVersion]
            || afterParts is not [var afterTool, var afterVersion]
            || !string.Equals(beforeTool, afterTool, StringComparison.Ordinal)
            || !IsSameMajorRange(beforeVersion, afterVersion);
    }

    private static string? StringValueOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    // Below 1.0.0 a minor version may break, as semver says, so it counts like a major one.
    private static bool IsSameMajorRange(string? before, string? after)
    {
        if (before is null || after is null) return false;
        if (string.Equals(before, after, StringComparison.Ordinal)) return true;

        Match from = PlainSemverRangeRegex().Match(before);
        Match to = PlainSemverRangeRegex().Match(after);
        return from.Success
            && to.Success
            && string.Equals(from.Groups["op"].Value, to.Groups["op"].Value, StringComparison.Ordinal)
            && string.Equals(from.Groups["major"].Value, to.Groups["major"].Value, StringComparison.Ordinal)
            && (from.Groups["major"].Value != "0" ||
                string.Equals(from.Groups["minor"].Value, to.Groups["minor"].Value, StringComparison.Ordinal));
    }

    private static bool RootPackageJsonDependenciesChanged(string repoRoot, string? compareBase, bool preCommit)
    {
        string baselineRevision = string.IsNullOrEmpty(compareBase) ? "HEAD" : compareBase;
        string? before = GitRevisionScopeService.ReadFileAtRevision(repoRoot, baselineRevision, "package.json");
        string? after;
        if (preCommit)
        {
            after = GitRevisionScopeService.ReadFileAtRevision(repoRoot, "", "package.json");
        }
        else
        {
            string workingPath = Path.Combine(repoRoot, "package.json");
            after = File.Exists(workingPath) ? File.ReadAllText(workingPath) : null;
        }

        return PackageJsonDependenciesChanged(before, after);
    }

    private static (List<string> ChangedFiles, List<string> AdrCandidateFiles, string? CompareBase) ResolveChangedAndAdrFiles(
        string repoRoot,
        bool preCommit,
        string? baseRef,
        string? pushBefore,
        string? eventName,
        string? gitRef)
    {
        var changed = new List<string>();
        var adrCandidates = new List<string>();

        string effectiveBaseRef = GitRevisionScopeService.NormalizeBaseRef(baseRef);
        string? headCommit = GitRevisionScopeService.TryResolveCommitSha(repoRoot, "HEAD");

        if (preCommit)
        {
            foreach (string staged in GitRevisionScopeService.GetStagedFiles(repoRoot, includeDeletions: false))
            {
                changed.Add(staged);
                adrCandidates.Add(staged);
            }

            string? branchCompareBase = GitRevisionScopeService.TryResolveBranchCompareBase(repoRoot, effectiveBaseRef);
            if (!string.IsNullOrEmpty(branchCompareBase) &&
                !string.IsNullOrEmpty(headCommit) &&
                !string.Equals(branchCompareBase, headCommit, StringComparison.Ordinal))
            {
                foreach (string committed in GitRevisionScopeService.GetChangedFilesBetweenCommits(repoRoot, branchCompareBase, headCommit, includeDeletions: false))
                {
                    adrCandidates.Add(committed);
                }
            }

            return (changed, adrCandidates, branchCompareBase);
        }

        var eventScope = GitRevisionScopeService.ResolveEventScope(repoRoot, effectiveBaseRef, pushBefore, eventName, gitRef);
        string? compareBase = eventScope.Kind switch
        {
            GitEventScopeKind.TargetRef or GitEventScopeKind.UnprotectedTargetRef => null,
            _ => eventScope.CompareBase,
        };

        if (!string.IsNullOrEmpty(compareBase) &&
            !string.IsNullOrEmpty(headCommit) &&
            !string.Equals(compareBase, headCommit, StringComparison.Ordinal))
        {
            IEnumerable<string> committedChanges = GitRevisionScopeService.GetChangedFilesBetweenCommits(
                repoRoot,
                compareBase,
                headCommit,
                includeDeletions: false);

            if (eventScope.Kind == GitEventScopeKind.BranchDiff)
            {
                var differsFromBaseRef = GitRevisionScopeService.TryGetPathsDifferingFromRevision(repoRoot, effectiveBaseRef, cached: false);
                if (differsFromBaseRef is not null)
                {
                    var differingSet = new HashSet<string>(differsFromBaseRef, StringComparer.OrdinalIgnoreCase);
                    committedChanges = committedChanges.Where(differingSet.Contains);
                }
            }

            foreach (string file in committedChanges)
            {
                changed.Add(file);
                adrCandidates.Add(file);
            }
        }

        foreach (string workingFile in GitRevisionScopeService.GetWorkingTreeChanges(repoRoot, includeDeletions: false, includeUntracked: true))
        {
            changed.Add(workingFile);
            adrCandidates.Add(workingFile);
        }

        return (changed, adrCandidates, compareBase);
    }
}
