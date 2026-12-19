using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.ToolingCore.Primitives;

namespace Cadence.ToolingCore.Services;

public static partial class EnvVarExtractorService
{
    [GeneratedRegex(@"GetEnvironmentVariable\s*\(\s*""([^""]+)""")]
    private static partial Regex DotnetEnvRegex();

    [GeneratedRegex(@"(?:Configuration|configuration|GetService<IConfiguration>\(\)\??|GetRequiredService<IConfiguration>\(\))\s*\[\s*""([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+)""\s*\]|\.(?:GetValue(?:<[^>]+>)?|GetSection)\s*\(\s*""([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+)""|\bconfiguration\s*,\s*""([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+)""")]
    private static partial Regex DotnetConfigLiteralRegex();

    [GeneratedRegex(@"\bconst\s+string\s+\w*(?:Configuration|Config|ConnectionString)Key\s*=\s*""([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+)""")]
    private static partial Regex DotnetConfigKeyConstantRegex();

    [GeneratedRegex(@"\bconst\s+string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*""([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+)""")]
    private static partial Regex DotnetScreamingConstantDeclRegex();

    [GeneratedRegex(@"(?:(?:Configuration|configuration|GetService<IConfiguration>\(\)\??|GetRequiredService<IConfiguration>\(\))\s*\[\s*([A-Za-z_][A-Za-z0-9_.]*)\s*\]|\.(?:GetValue(?:<[^>]+>)?|GetSection)\s*\(\s*([A-Za-z_][A-Za-z0-9_.]*)|(?:Environment\.)?GetEnvironmentVariable\s*\(\s*([A-Za-z_][A-Za-z0-9_.]*)\s*\))")]
    private static partial Regex DotnetConfigIdentifierRefRegex();

    [GeneratedRegex(@"import\.meta\.env\.(VITE_[A-Z0-9_]+)")]
    private static partial Regex ViteImportMetaEnvRegex();

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex ParentheticalNoteRegex();

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex BacktickTokenRegex();

    [GeneratedRegex(@"`((?:apps|packages|platform|products|scripts|tests|docs|\.github)/[^`\s]+)`")]
    private static partial Regex CitedRepoPathRegex();

    [GeneratedRegex(@":\d+(?:-\d+)?$")]
    private static partial Regex LineSuffixRegex();

    private static readonly HashSet<string> IgnoredOsEnvironmentVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "PATHEXT", "HOME", "USER", "USERNAME", "USERPROFILE",
        "APPDATA", "LOCALAPPDATA", "SYSTEMROOT", "COMSPEC",
        "TMP", "TEMP", "TMPDIR", "SHELL", "TERM", "NO_COLOR",
    };

    private static readonly string[] SearchDirs = ["apps", "packages", "platform", "products"];

    /// <summary>
    /// Extracts environment variable and configuration reads across <c>apps/</c>, <c>packages/</c>,
    /// <c>platform/</c>, and <c>products/</c> and validates them against <c>docs/env/*.json</c> shards
    /// (or monolithic <c>.env.example</c> / <c>docs/ENVIRONMENT_VARIABLES.md</c>).
    /// Reads staged Git index blobs hermetically when <paramref name="preCommit"/> is true.
    /// </summary>
    public static int ExtractAndValidateEnvVars(
        bool checkOnly = true,
        string? repoRoot = null,
        bool preCommit = false,
        GitIndexReader? indexReader = null)
    {
        repoRoot ??= WorkspacePrimitives.FindRepoRoot();
        Console.WriteLine("Extracting and verifying environment variable declarations...");

        var reader = GitIndexReader.ResolvePreCommitReader(repoRoot, preCommit, indexReader, out var ownedReader);
        using (ownedReader)
        {
            var envVars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var screamingConstantsByIdent = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var referencedConfigIdents = new HashSet<string>(StringComparer.Ordinal);

            ScanSourceFiles(repoRoot, reader, envVars, screamingConstantsByIdent, referencedConfigIdents);

            foreach (string identRef in referencedConfigIdents)
            {
                int lastDot = identRef.LastIndexOf('.');
                string shortIdent = lastDot >= 0 ? identRef[(lastDot + 1)..] : identRef;
                if (screamingConstantsByIdent.TryGetValue(shortIdent, out var values))
                {
                    foreach (string val in values)
                    {
                        envVars.Add(val);
                    }
                }
            }

            envVars.RemoveWhere(IgnoredOsEnvironmentVariables.Contains);
            Console.WriteLine($"Discovered {envVars.Count} distinct environment variable accesses in code.");

            string envExamplePath = Path.Combine(repoRoot, ".env.example");
            string envDocPath = Path.Combine(repoRoot, "docs", "ENVIRONMENT_VARIABLES.md");

            bool envExampleExists = reader is not null ? reader.FileExists(".env.example") : File.Exists(envExamplePath);
            if (!envExampleExists)
            {
                Console.WriteLine($"[ERROR] .env.example not found at {envExamplePath}");
                return 1;
            }

            bool hasError = false;

            if (checkOnly)
            {
                if (EnvRegistryShardLoader.HasShardedRegistry(repoRoot, reader))
                {
                    hasError |= ValidateAgainstShards(repoRoot, envVars, envExamplePath, envDocPath, reader);
                }
                else
                {
                    hasError |= ValidateAgainstMonolithicFiles(repoRoot, envVars, envExamplePath, envDocPath, reader);
                }
            }

            if (hasError)
            {
                Console.WriteLine("❌ Environment variable verification failed with discrepancies.");
                return 1;
            }

            Console.WriteLine("✔ Environment variable extraction and verification complete.");
            return 0;
        }
    }

    private static void ScanSourceFiles(
        string repoRoot,
        GitIndexReader? reader,
        HashSet<string> envVars,
        Dictionary<string, HashSet<string>> screamingConstantsByIdent,
        HashSet<string> referencedConfigIdents)
    {
        if (reader is { HasAuthoritativeIndex: true })
        {
            StringComparison pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            foreach (string relPath in reader.Paths)
            {
                if (!StartsWithAnySearchDir(relPath, pathComparison) || IsExcludedSourcePath(relPath))
                {
                    continue;
                }

                string ext = Path.GetExtension(relPath).ToLowerInvariant();
                if (!IsSupportedSourceExtension(ext) || !reader.TryReadText(relPath, out string content))
                {
                    continue;
                }

                ExtractFromSourceContent(ext, content, envVars, screamingConstantsByIdent, referencedConfigIdents);
            }

            return;
        }

        foreach (string dir in SearchDirs)
        {
            string fullPath = Path.Combine(repoRoot, dir);
            if (!Directory.Exists(fullPath)) continue;

            foreach (string file in Directory.EnumerateFiles(fullPath, "*.*", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (IsExcludedSourcePath(normalized))
                {
                    continue;
                }

                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (!IsSupportedSourceExtension(ext))
                {
                    continue;
                }

                string content;
                try { content = File.ReadAllText(file); } catch { continue; }

                ExtractFromSourceContent(ext, content, envVars, screamingConstantsByIdent, referencedConfigIdents);
            }
        }
    }

    private static bool StartsWithAnySearchDir(string relPath, StringComparison comparison)
    {
        foreach (string dir in SearchDirs)
        {
            if (relPath.Length > dir.Length &&
                relPath[dir.Length] == '/' &&
                relPath.AsSpan(0, dir.Length).Equals(dir.AsSpan(), comparison))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsExcludedSourcePath(string normalizedPath) =>
        normalizedPath.Contains("/bin/", StringComparison.Ordinal) ||
        normalizedPath.Contains("/obj/", StringComparison.Ordinal) ||
        normalizedPath.Contains("/dist/", StringComparison.Ordinal) ||
        normalizedPath.Contains("/node_modules/", StringComparison.Ordinal) ||
        normalizedPath.Contains("/tests/", StringComparison.Ordinal);

    private static bool IsSupportedSourceExtension(string ext) =>
        ext is ".cs" or ".js" or ".mjs" or ".cjs" or ".ts" or ".vue";

    private static void ExtractFromSourceContent(
        string ext,
        string content,
        HashSet<string> envVars,
        Dictionary<string, HashSet<string>> screamingConstantsByIdent,
        HashSet<string> referencedConfigIdents)
    {
        if (ext == ".cs")
        {
            ExtractDotnetEnvVarsFromContent(content, envVars, screamingConstantsByIdent, referencedConfigIdents);
        }
        else
        {
            var viteMatches = ViteImportMetaEnvRegex().Matches(content);
            for (int i = 0; i < viteMatches.Count; i++)
            {
                if (viteMatches[i].Groups[1].Success)
                {
                    envVars.Add(viteMatches[i].Groups[1].Value);
                }
            }
        }
    }

    private static bool ValidateAgainstShards(
        string repoRoot,
        HashSet<string> codeEnvVars,
        string envExamplePath,
        string envDocPath,
        GitIndexReader? reader)
    {
        bool hasError = false;
        var loaded = EnvRegistryShardLoader.Load(repoRoot, reader);
        foreach (string err in loaded.Errors)
        {
            Console.WriteLine($"[ERROR] {err}");
            hasError = true;
        }

        var shardActiveCaseInsensitive = new HashSet<string>(loaded.ActiveEnvKeys, StringComparer.OrdinalIgnoreCase);
        var missingInShards = codeEnvVars
            .Where(v => !shardActiveCaseInsensitive.Contains(v))
            .Order(StringComparer.Ordinal)
            .ToList();

        if (missingInShards.Count > 0)
        {
            Console.WriteLine($"[ERROR] {missingInShards.Count} environment variables found in code are missing active declarations in docs/env/*.json:");
            foreach (string missing in missingInShards)
            {
                Console.WriteLine($"  - {missing}");
            }

            hasError = true;
        }

        string combinedCitedText = string.Join('\n', loaded.CitedTexts);
        foreach (string missingPath in FindMissingCitedPaths(repoRoot, combinedCitedText, reader))
        {
            Console.WriteLine($"[ERROR] docs/env/*.json cites non-existent repository path '{missingPath}'.");
            hasError = true;
        }

        bool envDocExists = reader is not null ? reader.FileExists(envDocPath) : File.Exists(envDocPath);
        if (!envDocExists)
        {
            Console.WriteLine($"[ERROR] Documentation file not found at {envDocPath}");
            hasError = true;
        }

        string? enforceFreshness = Environment.GetEnvironmentVariable("CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS");
        bool strictFreshness = string.Equals(enforceFreshness, "1", StringComparison.Ordinal) ||
                               string.Equals(enforceFreshness, "true", StringComparison.OrdinalIgnoreCase);
        if (strictFreshness)
        {
            hasError |= ValidateAgainstMonolithicFiles(repoRoot, codeEnvVars, envExamplePath, envDocPath, reader);

            var exampleVars = ExtractVarsFromEnvFile(envExamplePath, reader);
            var missingFromDiskExample = loaded.ActiveEnvKeys
                .Where(k => !exampleVars.Contains(k))
                .Order(StringComparer.Ordinal)
                .ToList();
            if (missingFromDiskExample.Count > 0)
            {
                Console.WriteLine($"[ERROR] {missingFromDiskExample.Count} active shard key(s) are missing from synthesized .env.example (CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS=1):");
                foreach (string key in missingFromDiskExample)
                {
                    Console.WriteLine($"  - {key}");
                }

                hasError = true;
            }

            var extraInDiskExample = exampleVars
                .Where(k => !loaded.ActiveEnvKeys.Contains(k))
                .Order(StringComparer.Ordinal)
                .ToList();
            if (extraInDiskExample.Count > 0)
            {
                Console.WriteLine($"[ERROR] {extraInDiskExample.Count} key(s) in .env.example are not declared in docs/env/*.json (CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS=1):");
                foreach (string key in extraInDiskExample)
                {
                    Console.WriteLine($"  - {key}");
                }

                hasError = true;
            }
        }

        return hasError;
    }

    private static bool ValidateAgainstMonolithicFiles(
        string repoRoot,
        HashSet<string> envVars,
        string envExamplePath,
        string envDocPath,
        GitIndexReader? reader)
    {
        bool hasError = false;
        var exampleVars = ExtractVarsFromEnvFile(envExamplePath, reader);
        var exampleVarsCaseInsensitive = new HashSet<string>(exampleVars, StringComparer.OrdinalIgnoreCase);
        var missingInExample = envVars
            .Where(v => !exampleVarsCaseInsensitive.Contains(v))
            .Order(StringComparer.Ordinal)
            .ToList();

        if (missingInExample.Count > 0)
        {
            Console.WriteLine($"[ERROR] {missingInExample.Count} environment variables found in code are missing active declarations in .env.example:");
            foreach (var missing in missingInExample)
            {
                Console.WriteLine($"  - {missing}");
            }

            hasError = true;
        }

        bool envDocExists = reader is not null ? reader.FileExists(envDocPath) : File.Exists(envDocPath);
        if (envDocExists)
        {
            string docText = ReadText(envDocPath, reader);
            var docConcreteKeys = ExtractConcreteDocKeys(docText);

            foreach (var v in exampleVars.Order(StringComparer.Ordinal))
            {
                if (!docConcreteKeys.Contains(v) && !docText.Contains($"`{v}`", StringComparison.Ordinal))
                {
                    Console.WriteLine($"[ERROR] Environment variable '{v}' in .env.example is missing from docs/ENVIRONMENT_VARIABLES.md");
                    hasError = true;
                }
            }

            var missingFromExample = docConcreteKeys
                .Where(k => !exampleVars.Contains(k))
                .Order(StringComparer.Ordinal)
                .ToList();
            if (missingFromExample.Count > 0)
            {
                Console.WriteLine($"[ERROR] {missingFromExample.Count} concrete environment variable(s) documented in docs/ENVIRONMENT_VARIABLES.md are missing active declarations in .env.example:");
                foreach (string key in missingFromExample)
                {
                    Console.WriteLine($"  - {key}");
                }

                hasError = true;
            }

            foreach (string missingPath in FindMissingCitedPaths(repoRoot, docText, reader))
            {
                Console.WriteLine($"[ERROR] docs/ENVIRONMENT_VARIABLES.md cites non-existent repository path '{missingPath}'.");
                hasError = true;
            }
        }
        else
        {
            Console.WriteLine($"[ERROR] Documentation file not found at {envDocPath}");
            hasError = true;
        }

        return hasError;
    }

    private static void ExtractDotnetEnvVarsFromContent(
        string content,
        HashSet<string> envVars,
        Dictionary<string, HashSet<string>> screamingConstantsByIdent,
        HashSet<string> referencedConfigIdents)
    {
        var csMatches = DotnetEnvRegex().Matches(content);
        for (int i = 0; i < csMatches.Count; i++)
        {
            if (csMatches[i].Groups[1].Success)
            {
                envVars.Add(csMatches[i].Groups[1].Value.Trim());
            }
        }

        var configLiteralMatches = DotnetConfigLiteralRegex().Matches(content);
        for (int i = 0; i < configLiteralMatches.Count; i++)
        {
            var m = configLiteralMatches[i];
            for (int g = 1; g <= 3; g++)
            {
                if (m.Groups[g].Success)
                {
                    envVars.Add(m.Groups[g].Value.Trim());
                }
            }
        }

        var configConstMatches = DotnetConfigKeyConstantRegex().Matches(content);
        for (int i = 0; i < configConstMatches.Count; i++)
        {
            if (configConstMatches[i].Groups[1].Success)
            {
                envVars.Add(configConstMatches[i].Groups[1].Value.Trim());
            }
        }

        var constDecls = DotnetScreamingConstantDeclRegex().Matches(content);
        for (int i = 0; i < constDecls.Count; i++)
        {
            string ident = constDecls[i].Groups[1].Value;
            string val = constDecls[i].Groups[2].Value.Trim();
            if (!screamingConstantsByIdent.TryGetValue(ident, out var list))
            {
                list = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                screamingConstantsByIdent[ident] = list;
            }
            list.Add(val);
        }

        var identRefs = DotnetConfigIdentifierRefRegex().Matches(content);
        for (int i = 0; i < identRefs.Count; i++)
        {
            var m = identRefs[i];
            for (int g = 1; g <= 3; g++)
            {
                if (m.Groups[g].Success)
                {
                    referencedConfigIdents.Add(m.Groups[g].Value);
                }
            }
        }
    }

    /// <summary>
    /// Extracts active variable names from a dotenv file (reading from <paramref name="reader"/> when provided).
    /// </summary>
    public static HashSet<string> ExtractVarsFromEnvFile(string filePath, GitIndexReader? reader = null)
    {
        var vars = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in ReadLines(filePath, reader))
        {
            string trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;

            if (trimmed.Contains('=', StringComparison.Ordinal))
            {
                string key = trimmed.Split('=', 2)[0].Trim();
                if (!string.IsNullOrEmpty(key))
                {
                    vars.Add(key);
                }
            }
        }
        return vars;
    }

    public static HashSet<string> ExtractConcreteDocKeys(string docText)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (string rawLine in docText.Split('\n'))
        {
            string line = rawLine.Trim();
            if (!line.StartsWith('|') || line.Contains("---", StringComparison.Ordinal))
            {
                continue;
            }

            string[] parts = line.Split('|');
            if (parts.Length < 3)
            {
                continue;
            }

            string col1 = ParentheticalNoteRegex().Replace(parts[1].Trim(), "");
            if (col1.Length == 0 || string.Equals(col1, "Key", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (Match tokenMatch in BacktickTokenRegex().Matches(col1))
            {
                string token = tokenMatch.Groups[1].Value.Trim();
                if (token.Length == 0 ||
                    token.Contains('<', StringComparison.Ordinal) ||
                    token.Contains('>', StringComparison.Ordinal) ||
                    token.Contains('*', StringComparison.Ordinal) ||
                    token.StartsWith("__", StringComparison.Ordinal))
                {
                    continue;
                }

                keys.Add(token);
            }
        }

        return keys;
    }

    /// <summary>
    /// Returns all backticked repository paths cited in <paramref name="docText"/> that do not exist
    /// (checking the staged Git index when <paramref name="reader"/> is provided).
    /// </summary>
    public static IReadOnlyList<string> FindMissingCitedPaths(string repoRoot, string docText, GitIndexReader? reader = null)
    {
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match match in CitedRepoPathRegex().Matches(docText))
        {
            string raw = match.Groups[1].Value.TrimEnd('.', ',', ';', ')');
            string pathOnly = LineSuffixRegex().Replace(raw, "");
            if (pathOnly.Contains('<', StringComparison.Ordinal) ||
                pathOnly.Contains('>', StringComparison.Ordinal) ||
                pathOnly.Contains('*', StringComparison.Ordinal) ||
                !seen.Add(raw))
            {
                continue;
            }

            bool exists = reader is not null
                ? reader.FileExists(pathOnly) || reader.DirectoryExists(pathOnly)
                : File.Exists(Path.Combine(repoRoot, pathOnly.Replace('/', Path.DirectorySeparatorChar))) ||
                  Directory.Exists(Path.Combine(repoRoot, pathOnly.Replace('/', Path.DirectorySeparatorChar)));
            if (!exists)
            {
                missing.Add(raw);
            }
        }

        return missing;
    }

    private static string ReadText(string filePath, GitIndexReader? reader)
    {
        if (reader is null) return File.ReadAllText(filePath);
        return reader.TryReadText(filePath, out string staged) ? staged : string.Empty;
    }

    private static IEnumerable<string> ReadLines(string filePath, GitIndexReader? reader)
    {
        if (reader is null) return File.ReadLines(filePath);
        return reader.TryReadLines(filePath, out string[] staged) ? staged : [];
    }
}
