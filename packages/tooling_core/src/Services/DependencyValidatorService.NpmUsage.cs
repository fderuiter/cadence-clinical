using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    private static readonly string[] FrontendSourceExtensions =
    [
        ".js",
        ".mjs",
        ".cjs",
        ".ts",
        ".mts",
        ".cts",
        ".vue",
        ".css",
        ".html",
    ];

    [GeneratedRegex(
        @"(?:(?:\bfrom|\bimport)\s*['""](?<spec>[^'""\r\n]+)['""]|\b(?:import|require(?:\.resolve)?|req|vi\.mock|vitest\.mock)\s*\(\s*['""](?<spec>[^'""\r\n]+)['""]\s*\)|@import\s+['""](?<spec>[^'""\r\n]+)['""])",
        RegexOptions.CultureInvariant)]
    private static partial Regex JsModuleSpecifierRegex();

    private static int ValidateWorkspaceNpmPackageUsage(
        RepoSnapshot snapshot,
        IReadOnlyList<string> packageManifests)
    {
        if (packageManifests.Count == 0)
        {
            return 0;
        }

        var sourceFiles = snapshot.EnumerateFiles(static rel =>
            FrontendSourceExtensions.Any(ext => rel.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));
        var tsconfigFiles = snapshot.EnumerateFiles(static rel =>
            Path.GetFileName(rel).StartsWith("tsconfig", StringComparison.OrdinalIgnoreCase) &&
            rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

        // Isolated manifest-only unit-test temp directories have zero JS/TS/Vue/HTML/CSS or tsconfig files.
        if (sourceFiles.Count == 0 && tsconfigFiles.Count == 0)
        {
            return 0;
        }

        var importedPackages = new HashSet<string>(StringComparer.Ordinal);
        bool hasNodeBuiltinImport = false;
        bool hasTypeScriptFiles = tsconfigFiles.Count > 0;
        bool hasVueFiles = false;
        bool hasJsdomEnvironmentConfig = false;
        bool hasCoverageV8Config = false;
        bool hasTsEslintPluginRule = false;

        foreach (string relPath in sourceFiles)
        {
            if (relPath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                relPath.EndsWith(".mts", StringComparison.OrdinalIgnoreCase) ||
                relPath.EndsWith(".cts", StringComparison.OrdinalIgnoreCase))
            {
                hasTypeScriptFiles = true;
            }

            if (relPath.EndsWith(".vue", StringComparison.OrdinalIgnoreCase))
            {
                hasVueFiles = true;
            }

            if (!snapshot.TryReadText(relPath, out string rawContent, out _))
            {
                continue;
            }

            string stripped = relPath.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                ? StripHtmlComments(rawContent)
                : StripJsAndCssComments(rawContent);

            foreach (Match match in JsModuleSpecifierRegex().Matches(stripped))
            {
                string spec = match.Groups["spec"].Value.Trim();
                if (spec.StartsWith("node:", StringComparison.Ordinal))
                {
                    hasNodeBuiltinImport = true;
                    continue;
                }

                string? pkgName = TryExtractNpmPackageName(spec);
                if (pkgName is not null)
                {
                    importedPackages.Add(pkgName);
                }
            }

            string fileName = Path.GetFileName(relPath);
            if ((fileName.StartsWith("vite.config.", StringComparison.OrdinalIgnoreCase) ||
                 fileName.StartsWith("vitest.config.", StringComparison.OrdinalIgnoreCase)) &&
                stripped.Contains("jsdom", StringComparison.Ordinal))
            {
                hasJsdomEnvironmentConfig = true;
            }

            if ((fileName.StartsWith("vite.config.", StringComparison.OrdinalIgnoreCase) ||
                 fileName.StartsWith("vitest.config.", StringComparison.OrdinalIgnoreCase)) &&
                stripped.Contains("\"v8\"", StringComparison.Ordinal))
            {
                hasCoverageV8Config = true;
            }

            if (fileName.StartsWith("eslint.config.", StringComparison.OrdinalIgnoreCase) &&
                stripped.Contains("@typescript-eslint", StringComparison.Ordinal))
            {
                hasTsEslintPluginRule = true;
            }
        }

        foreach (string tsconfigPath in tsconfigFiles)
        {
            if (snapshot.TryReadText(tsconfigPath, out string rawTsconfig, out _))
            {
                string strippedTsconfig = StripJsAndCssComments(rawTsconfig);
                if (strippedTsconfig.Contains("\"node\"", StringComparison.Ordinal))
                {
                    hasNodeBuiltinImport = true;
                }
            }
        }

        var scriptTokens = new HashSet<string>(StringComparer.Ordinal);
        var declaredByManifest = new List<(string ManifestPath, List<string> Packages)>(packageManifests.Count);

        foreach (string manifestPath in packageManifests)
        {
            if (!snapshot.TryReadText(manifestPath, out string json, out _))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (root.TryGetProperty("scripts", out var scriptsObj) && scriptsObj.ValueKind == JsonValueKind.Object)
                {
                    foreach (var scriptProp in scriptsObj.EnumerateObject())
                    {
                        if (scriptProp.Value.ValueKind == JsonValueKind.String)
                        {
                            CollectScriptCommandTokens(scriptProp.Value.GetString() ?? string.Empty, scriptTokens);
                        }
                    }
                }

                var declared = new List<string>();
                foreach (string section in DependencySections)
                {
                    if (root.TryGetProperty(section, out var depsObj) && depsObj.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var dep in depsObj.EnumerateObject())
                        {
                            if (!declared.Contains(dep.Name, StringComparer.Ordinal))
                            {
                                declared.Add(dep.Name);
                            }
                        }
                    }
                }

                declaredByManifest.Add((manifestPath, declared));
            }
            catch (JsonException)
            {
                // Syntax errors are already reported by ValidateWorkspacePackageManifests.
            }
        }

        int errors = 0;
        foreach (var (manifestPath, packages) in declaredByManifest)
        {
            foreach (string pkg in packages)
            {
                if (!IsNpmPackageUsed(
                        pkg,
                        importedPackages,
                        scriptTokens,
                        hasNodeBuiltinImport,
                        hasTypeScriptFiles,
                        hasVueFiles,
                        hasJsdomEnvironmentConfig,
                        hasCoverageV8Config,
                        hasTsEslintPluginRule))
                {
                    Console.WriteLine(
                        $"[DEPENDENCY VIOLATION] {manifestPath} declares unused npm dependency '{pkg}'; remove it and refresh pnpm-lock.yaml.");
                    errors++;
                }
            }
        }

        return errors;
    }

    private static bool IsNpmPackageUsed(
        string pkg,
        HashSet<string> importedPackages,
        HashSet<string> scriptTokens,
        bool hasNodeBuiltinImport,
        bool hasTypeScriptFiles,
        bool hasVueFiles,
        bool hasJsdomEnvironmentConfig,
        bool hasCoverageV8Config,
        bool hasTsEslintPluginRule)
    {
        if (importedPackages.Contains(pkg) || scriptTokens.Contains(pkg))
        {
            return true;
        }

        return pkg switch
        {
            "typescript" => hasTypeScriptFiles || scriptTokens.Contains("tsc") || scriptTokens.Contains("vue-tsc") || importedPackages.Contains("vue"),
            "@types/node" => hasNodeBuiltinImport,
            "@playwright/test" => scriptTokens.Contains("playwright"),
            "@vitest/coverage-v8" => hasCoverageV8Config || scriptTokens.Contains("--coverage"),
            "jsdom" => hasJsdomEnvironmentConfig,
            "vue" => hasVueFiles,
            "@typescript-eslint/eslint-plugin" or "@typescript-eslint/parser" =>
                hasTsEslintPluginRule && importedPackages.Contains("typescript-eslint"),
            _ => false,
        };
    }

    private static string? TryExtractNpmPackageName(string specifier)
    {
        if (string.IsNullOrWhiteSpace(specifier) ||
            specifier.StartsWith('.') ||
            specifier.StartsWith('/') ||
            specifier.StartsWith('#') ||
            specifier.StartsWith("@/", StringComparison.Ordinal) ||
            specifier.StartsWith("~/", StringComparison.Ordinal) ||
            specifier.StartsWith("virtual:", StringComparison.Ordinal) ||
            specifier.Contains("://", StringComparison.Ordinal) ||
            specifier.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        int queryIndex = specifier.IndexOf('?', StringComparison.Ordinal);
        int hashIndex = specifier.IndexOf('#', StringComparison.Ordinal);
        int cutIndex = queryIndex >= 0 && hashIndex >= 0
            ? Math.Min(queryIndex, hashIndex)
            : Math.Max(queryIndex, hashIndex);
        string clean = cutIndex >= 0 ? specifier[..cutIndex] : specifier;
        if (clean.StartsWith('@'))
        {
            int slash = clean.IndexOf('/', StringComparison.Ordinal);
            if (slash <= 1)
            {
                return null;
            }

            int secondSlash = clean.IndexOf('/', slash + 1);
            return secondSlash > 0 ? clean[..secondSlash] : clean;
        }

        int firstSlash = clean.IndexOf('/', StringComparison.Ordinal);
        return firstSlash > 0 ? clean[..firstSlash] : clean;
    }

    private static void CollectScriptCommandTokens(string command, HashSet<string> tokens)
    {
        int i = 0;
        while (i < command.Length)
        {
            while (i < command.Length && (char.IsWhiteSpace(command[i]) || command[i] is '&' or '|' or ';' or '(' or ')' or '"' or '\''))
            {
                i++;
            }

            if (i >= command.Length)
            {
                break;
            }

            int start = i;
            while (i < command.Length && !char.IsWhiteSpace(command[i]) && command[i] is not ('&' or '|' or ';' or '(' or ')' or '"' or '\''))
            {
                i++;
            }

            string token = command[start..i];
            int eq = token.IndexOf('=', StringComparison.Ordinal);
            if (eq < 0)
            {
                tokens.Add(token);
            }
        }
    }
}
