using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    private static readonly HashSet<string> IgnoredFrontendDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules",
        ".git",
        ".claude",
        ".venv",
        "venv",
        "dist",
        "bin",
        "obj",
        "coverage",
        "playwright-report",
        "test-results",
        "TestResults",
        ".pytest_cache",
        "cache",
        ".temp",
    };

    private static readonly HashSet<string> FrontendSourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js",
        ".mjs",
        ".cjs",
        ".jsx",
        ".ts",
        ".mts",
        ".cts",
        ".tsx",
        ".vue",
        ".css",
        ".html",
    };

    private sealed record WorkspaceFrontendCorpus(
        string StrippedJsAndVueSource,
        string ScriptsCorpus,
        string TsConfigCorpus,
        string ToolingRunnerCorpus,
        bool HasTypeScriptFilesOrConfigs);

    private static int ValidateWorkspaceNpmPackageUsage(
        RepoSnapshot snapshot,
        IReadOnlyList<string> packageManifests)
    {
        if (packageManifests.Count == 0)
        {
            return 0;
        }

        var sourceCorpus = BuildWorkspaceFrontendCorpus(snapshot, packageManifests);
        int errors = 0;

        foreach (string manifestPath in packageManifests)
        {
            if (!snapshot.TryReadText(manifestPath, out string json, out _))
            {
                continue;
            }

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (string section in DependencySections)
            {
                if (!root.TryGetProperty(section, out var depsObj) || depsObj.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (var dep in depsObj.EnumerateObject())
                {
                    if (!IsNpmPackageUsedInWorkspace(dep.Name, sourceCorpus))
                    {
                        Console.WriteLine(
                            $"[DEPENDENCY VIOLATION] {manifestPath} ({section}) declares unused npm package '{dep.Name}'; remove it and refresh pnpm-lock.yaml, or import/invoke it in non-comment workspace source, config, or scripts.");
                        errors++;
                    }
                }
            }
        }

        return errors;
    }

    private static WorkspaceFrontendCorpus BuildWorkspaceFrontendCorpus(
        RepoSnapshot snapshot,
        IReadOnlyList<string> packageManifests)
    {
        var jsBuilder = new StringBuilder();
        var scriptsBuilder = new StringBuilder();
        var tsConfigBuilder = new StringBuilder();
        var toolingBuilder = new StringBuilder();
        bool hasTsFilesOrConfigs = false;

        foreach (string manifestPath in packageManifests)
        {
            if (!snapshot.TryReadText(manifestPath, out string manifestJson, out _))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(manifestJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("scripts", out var scriptsObj) &&
                    scriptsObj.ValueKind == JsonValueKind.Object)
                {
                    foreach (var scriptProp in scriptsObj.EnumerateObject())
                    {
                        if (scriptProp.Value.ValueKind == JsonValueKind.String)
                        {
                            scriptsBuilder.AppendLine(scriptProp.Value.GetString());
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Syntax errors are reported by ValidateSinglePackageManifest.
            }
        }

        foreach (string relPath in DiscoverWorkspaceFrontendFiles(snapshot))
        {
            if (!snapshot.TryReadText(relPath, out string content, out _))
            {
                continue;
            }

            string fileName = Path.GetFileName(relPath);
            if (fileName.StartsWith("tsconfig", StringComparison.OrdinalIgnoreCase) &&
                fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                hasTsFilesOrConfigs = true;
                tsConfigBuilder.AppendLine(StripJsComments(content));
                continue;
            }

            if (relPath.StartsWith("packages/tooling_core/src/Services/", StringComparison.Ordinal) &&
                relPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                if (!fileName.StartsWith("DependencyValidatorService", StringComparison.Ordinal))
                {
                    toolingBuilder.AppendLine(StripCSharpComments(content));
                }

                continue;
            }

            if (relPath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                relPath.EndsWith(".mts", StringComparison.OrdinalIgnoreCase) ||
                relPath.EndsWith(".cts", StringComparison.OrdinalIgnoreCase) ||
                relPath.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase))
            {
                hasTsFilesOrConfigs = true;
            }

            jsBuilder.AppendLine(StripJsOrVueComments(content, relPath));
        }

        return new WorkspaceFrontendCorpus(
            jsBuilder.ToString(),
            scriptsBuilder.ToString(),
            tsConfigBuilder.ToString(),
            toolingBuilder.ToString(),
            hasTsFilesOrConfigs);
    }

    private static List<string> DiscoverWorkspaceFrontendFiles(RepoSnapshot snapshot)
    {
        if (snapshot.Reader is { HasAuthoritativeIndex: true })
        {
            return [.. snapshot.Reader.Paths
                .Where(IsScannableWorkspaceFrontendFile)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)];
        }

        var results = new List<string>();
        CollectWorkspaceFrontendFiles(snapshot.RepoRoot, snapshot.RepoRoot, results);
        results.Sort(StringComparer.Ordinal);
        return results;
    }

    private static bool IsScannableWorkspaceFrontendFile(string relativePath)
    {
        if (HasIgnoredSegment(relativePath, IgnoredFrontendDirectoryNames))
        {
            return false;
        }

        string fileName = Path.GetFileName(relativePath);
        if (fileName.StartsWith("tsconfig", StringComparison.OrdinalIgnoreCase) &&
            fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (relativePath.StartsWith("packages/tooling_core/src/Services/", StringComparison.Ordinal) &&
            relativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return FrontendSourceExtensions.Contains(Path.GetExtension(relativePath));
    }

    private static void CollectWorkspaceFrontendFiles(string repoRoot, string currentDir, List<string> results)
    {
        if (!Directory.Exists(currentDir))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(currentDir))
        {
            string rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (IsScannableWorkspaceFrontendFile(rel))
            {
                results.Add(rel);
            }
        }

        foreach (string subDir in Directory.GetDirectories(currentDir))
        {
            if (IgnoredFrontendDirectoryNames.Contains(Path.GetFileName(subDir)))
            {
                continue;
            }

            CollectWorkspaceFrontendFiles(repoRoot, subDir, results);
        }
    }

    private static bool IsNpmPackageUsedInWorkspace(string packageName, WorkspaceFrontendCorpus corpus)
    {
        if (ContainsQuotedModuleSpecifier(corpus.StrippedJsAndVueSource, packageName) ||
            ContainsQuotedModuleSpecifier(corpus.ToolingRunnerCorpus, packageName))
        {
            return true;
        }

        string cliToken = ResolveNpmCliCommandName(packageName);
        if (ContainsCliCommandToken(corpus.ScriptsCorpus, cliToken) ||
            ContainsQuotedLiteral(corpus.ToolingRunnerCorpus, cliToken))
        {
            return true;
        }

        return IsClassifiedEcosystemNpmPackageUsed(packageName, corpus);
    }

    private static string ResolveNpmCliCommandName(string packageName) =>
        packageName switch
        {
            "@playwright/test" => "playwright",
            "typescript" => "tsc",
            _ => packageName,
        };

    private static bool IsClassifiedEcosystemNpmPackageUsed(string packageName, WorkspaceFrontendCorpus corpus)
    {
        if (string.Equals(packageName, "typescript", StringComparison.Ordinal))
        {
            return corpus.HasTypeScriptFilesOrConfigs ||
                   ContainsCliCommandToken(corpus.ScriptsCorpus, "vue-tsc");
        }

        if (string.Equals(packageName, "@types/node", StringComparison.Ordinal))
        {
            return corpus.HasTypeScriptFilesOrConfigs ||
                   ContainsQuotedLiteral(corpus.TsConfigCorpus, "node") ||
                   corpus.ScriptsCorpus.Contains("node ", StringComparison.Ordinal);
        }

        if (packageName.StartsWith("@types/", StringComparison.Ordinal))
        {
            string targetPkg = packageName["@types/".Length..];
            return ContainsQuotedLiteral(corpus.TsConfigCorpus, targetPkg) ||
                   ContainsQuotedModuleSpecifier(corpus.StrippedJsAndVueSource, targetPkg);
        }

        if (string.Equals(packageName, "@vitest/coverage-v8", StringComparison.Ordinal))
        {
            return corpus.ScriptsCorpus.Contains("--coverage", StringComparison.Ordinal) ||
                   ContainsQuotedLiteral(corpus.StrippedJsAndVueSource, "v8");
        }

        if (string.Equals(packageName, "@typescript-eslint/eslint-plugin", StringComparison.Ordinal) ||
            string.Equals(packageName, "@typescript-eslint/parser", StringComparison.Ordinal))
        {
            return ContainsQuotedModuleSpecifier(corpus.StrippedJsAndVueSource, "typescript-eslint") &&
                   ContainsQuotedLiteral(corpus.StrippedJsAndVueSource, "@typescript-eslint");
        }

        return false;
    }

    private static bool ContainsQuotedModuleSpecifier(string source, string packageName)
    {
        ReadOnlySpan<char> quotes = ['\'', '"', '`'];
        foreach (char q in quotes)
        {
            if (source.Contains($"{q}{packageName}{q}", StringComparison.Ordinal) ||
                source.Contains($"{q}{packageName}/", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsQuotedLiteral(string source, string literal)
    {
        ReadOnlySpan<char> quotes = ['\'', '"', '`'];
        foreach (char q in quotes)
        {
            if (source.Contains($"{q}{literal}{q}", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsCliCommandToken(string scriptsCorpus, string commandToken)
    {
        int start = 0;
        while (start < scriptsCorpus.Length)
        {
            int idx = scriptsCorpus.IndexOf(commandToken, start, StringComparison.Ordinal);
            if (idx < 0)
            {
                return false;
            }

            bool leftOk = idx == 0 || !IsNpmTokenChar(scriptsCorpus[idx - 1]);
            int after = idx + commandToken.Length;
            bool rightOk = after >= scriptsCorpus.Length || !IsNpmTokenChar(scriptsCorpus[after]);
            if (leftOk && rightOk)
            {
                return true;
            }

            start = idx + 1;
        }

        return false;
    }

    private static bool IsNpmTokenChar(char ch) =>
        char.IsLetterOrDigit(ch) || ch is '-' or '_' or '/' or '@';
}
