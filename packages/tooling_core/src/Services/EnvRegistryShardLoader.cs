using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// Loads and validates sharded environment variable registry files under <c>docs/env/</c>
/// using trim-safe and Native AOT-safe <see cref="JsonDocument"/> parsing.
/// </summary>
public static partial class EnvRegistryShardLoader
{
    [GeneratedRegex(@"^[a-z0-9-]+$")]
    private static partial Regex DomainNameRegex();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex ConcreteKeyRegex();

    public sealed record LoadedEnvShards(
        HashSet<string> ConcreteKeys,
        HashSet<string> ActiveEnvKeys,
        IReadOnlyList<string> CitedTexts,
        IReadOnlyList<string> Errors);

    /// <summary>
    /// Returns true when the repository contains a sharded <c>docs/env/manifest.json</c> registry
    /// (reading from the staged Git index when <paramref name="reader"/> is provided).
    /// </summary>
    public static bool HasShardedRegistry(string repoRoot, GitIndexReader? reader = null) =>
        reader is not null
            ? reader.FileExists("docs/env/manifest.json")
            : File.Exists(Path.Combine(repoRoot, "docs", "env", "manifest.json"));

    /// <summary>
    /// Loads and validates all sharded environment variable definitions under <c>docs/env/</c>,
    /// reading from staged Git blobs when <paramref name="reader"/> is provided.
    /// </summary>
    public static LoadedEnvShards Load(string repoRoot, GitIndexReader? reader = null)
    {
        var concreteKeys = new HashSet<string>(StringComparer.Ordinal);
        var activeEnvKeys = new HashSet<string>(StringComparer.Ordinal);
        var citedTexts = new List<string>();
        var errors = new List<string>();

        string envDir = Path.Combine(repoRoot, "docs", "env");
        string manifestPath = Path.Combine(envDir, "manifest.json");
        const string manifestRel = "docs/env/manifest.json";
        bool manifestExists = reader is not null ? reader.FileExists(manifestRel) : File.Exists(manifestPath);
        if (!manifestExists)
        {
            errors.Add($"Missing environment variable manifest at {manifestPath}");
            return new LoadedEnvShards(concreteKeys, activeEnvKeys, citedTexts, errors);
        }

        List<string> domains;
        try
        {
            byte[] manifestBytes;
            if (reader is not null)
            {
                if (!reader.TryReadBytes(manifestRel, out manifestBytes))
                {
                    errors.Add($"Failed to read {manifestRel} from staged Git index.");
                    return new LoadedEnvShards(concreteKeys, activeEnvKeys, citedTexts, errors);
                }
            }
            else
            {
                manifestBytes = File.ReadAllBytes(manifestPath);
            }

            using JsonDocument manifestDoc = JsonDocument.Parse(manifestBytes);
            JsonElement root = manifestDoc.RootElement;
            if (!root.TryGetProperty("domains", out JsonElement domainsElement) ||
                domainsElement.ValueKind != JsonValueKind.Array)
            {
                errors.Add("Invalid docs/env/manifest.json: expected non-empty 'domains' array.");
                return new LoadedEnvShards(concreteKeys, activeEnvKeys, citedTexts, errors);
            }

            domains = new List<string>();
            var seenDomains = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement item in domainsElement.EnumerateArray())
            {
                string? domain = item.GetString();
                if (string.IsNullOrWhiteSpace(domain) || !DomainNameRegex().IsMatch(domain))
                {
                    errors.Add($"Invalid domain name '{domain}' in docs/env/manifest.json.");
                    continue;
                }

                if (!seenDomains.Add(domain))
                {
                    errors.Add($"Duplicate domain '{domain}' in docs/env/manifest.json.");
                    continue;
                }

                domains.Add(domain);
            }

            if (root.TryGetProperty("doc_intro", out JsonElement introEl) && introEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement para in introEl.EnumerateArray())
                {
                    if (para.GetString() is { Length: > 0 } text)
                    {
                        citedTexts.Add(text);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            errors.Add($"Failed to parse docs/env/manifest.json: {ex.Message}");
            return new LoadedEnvShards(concreteKeys, activeEnvKeys, citedTexts, errors);
        }

        if (domains.Count == 0)
        {
            errors.Add("Invalid docs/env/manifest.json: 'domains' array is empty.");
            return new LoadedEnvShards(concreteKeys, activeEnvKeys, citedTexts, errors);
        }

        string[] subdirs;
        string[] actualFiles;
        if (reader is { HasAuthoritativeIndex: true })
        {
            const string envPrefix = "docs/env/";
            StringComparison pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            var stagedSubdirs = new SortedSet<string>(StringComparer.Ordinal);
            var stagedFiles = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string stagedPath in reader.Paths)
            {
                if (!stagedPath.StartsWith(envPrefix, pathComparison))
                {
                    continue;
                }

                string remainder = stagedPath[envPrefix.Length..];
                int slashIdx = remainder.IndexOf('/');
                if (slashIdx >= 0)
                {
                    stagedSubdirs.Add(remainder[..slashIdx]);
                }
                else if (remainder.Length > 0)
                {
                    stagedFiles.Add(remainder);
                }
            }

            subdirs = [.. stagedSubdirs];
            actualFiles = [.. stagedFiles];
        }
        else
        {
            subdirs = Directory.GetDirectories(envDir)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Order(StringComparer.Ordinal)
                .ToArray();
            actualFiles = Directory.GetFiles(envDir)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Order(StringComparer.Ordinal)
                .ToArray();
        }

        if (subdirs.Length > 0)
        {
            errors.Add($"Unexpected subdirectories in docs/env: {string.Join(", ", subdirs)}");
        }
        string[] expectedFiles = domains
            .Select(d => $"{d}.json")
            .Append("manifest.json")
            .Order(StringComparer.Ordinal)
            .ToArray();

        string[] missingFiles = expectedFiles.Except(actualFiles, StringComparer.Ordinal).ToArray();
        string[] unexpectedFiles = actualFiles.Except(expectedFiles, StringComparer.Ordinal).ToArray();
        if (missingFiles.Length > 0 || unexpectedFiles.Length > 0)
        {
            errors.Add(
                $"Invalid env shard set in docs/env. missing=[{string.Join(", ", missingFiles)}]; unexpected=[{string.Join(", ", unexpectedFiles)}]");
            return new LoadedEnvShards(concreteKeys, activeEnvKeys, citedTexts, errors);
        }

        var seenKeyOwners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string domain in domains)
        {
            string shardRel = $"docs/env/{domain}.json";
            string shardPath = Path.Combine(envDir, $"{domain}.json");
            try
            {
                byte[] shardBytes;
                if (reader is not null)
                {
                    if (!reader.TryReadBytes(shardRel, out shardBytes))
                    {
                        errors.Add($"Failed to read {shardRel} from staged Git index.");
                        continue;
                    }
                }
                else
                {
                    shardBytes = File.ReadAllBytes(shardPath);
                }

                using JsonDocument shardDoc = JsonDocument.Parse(shardBytes);
                JsonElement root = shardDoc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    errors.Add($"Expected JSON object in {shardRel}.");
                    continue;
                }

                string? declaredDomain = root.TryGetProperty("domain", out JsonElement domEl) ? domEl.GetString() : null;
                if (!string.Equals(declaredDomain, domain, StringComparison.Ordinal))
                {
                    errors.Add($"Shard domain mismatch in {shardRel}: expected '{domain}', found '{declaredDomain}'.");
                }

                string? title = root.TryGetProperty("title", out JsonElement titleEl) ? titleEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(title))
                {
                    errors.Add($"Missing non-empty 'title' in {shardRel}.");
                }

                CollectStringArray(root, "prose", citedTexts);
                CollectEntries(root, "entries", shardRel, concreteKeys, activeEnvKeys, seenKeyOwners, citedTexts, errors);

                if (root.TryGetProperty("tables", out JsonElement tablesEl) && tablesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement table in tablesEl.EnumerateArray())
                    {
                        CollectStringArray(table, "prose", citedTexts);
                        CollectEntries(table, "entries", shardRel, concreteKeys, activeEnvKeys, seenKeyOwners, citedTexts, errors);
                    }
                }

                if (root.TryGetProperty("subsections", out JsonElement subsEl) && subsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement sub in subsEl.EnumerateArray())
                    {
                        CollectEntries(sub, "entries", shardRel, concreteKeys, activeEnvKeys, seenKeyOwners, citedTexts, errors);
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                errors.Add($"Failed to parse {shardRel}: {ex.Message}");
            }
        }

        return new LoadedEnvShards(concreteKeys, activeEnvKeys, citedTexts, errors);
    }

    private static void CollectEntries(
        JsonElement parent,
        string propertyName,
        string shardRel,
        HashSet<string> concreteKeys,
        HashSet<string> activeEnvKeys,
        Dictionary<string, string> seenKeyOwners,
        List<string> citedTexts,
        List<string> errors)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement entriesEl) || entriesEl.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement entry in entriesEl.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"Invalid non-object entry in {shardRel}.");
                continue;
            }

            string? primaryKey = entry.TryGetProperty("key", out JsonElement keyEl) ? keyEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(primaryKey))
            {
                errors.Add($"Entry missing non-empty 'key' in {shardRel}.");
                continue;
            }

            CollectTextProperty(entry, "read_by", citedTexts);
            CollectTextProperty(entry, "default", citedTexts);
            CollectTextProperty(entry, "required", citedTexts);
            CollectTextProperty(entry, "purpose", citedTexts);
            CollectTextProperty(entry, "description", citedTexts);

            bool includeInEnvExample = !entry.TryGetProperty("include_in_env_example", out JsonElement incEl) ||
                                       incEl.ValueKind != JsonValueKind.False;
            bool commentedOut = entry.TryGetProperty("commented_out", out JsonElement comEl) &&
                                comEl.ValueKind == JsonValueKind.True;

            foreach (string key in ResolveConcreteKeys(entry, primaryKey))
            {
                if (!ConcreteKeyRegex().IsMatch(key))
                {
                    errors.Add($"Invalid concrete environment variable key '{key}' in {shardRel}.");
                    continue;
                }

                if (!seenKeyOwners.TryAdd(key, shardRel))
                {
                    errors.Add($"Duplicate environment variable key '{key}' found in {seenKeyOwners[key]} and {shardRel}.");
                    continue;
                }

                concreteKeys.Add(key);
                if (includeInEnvExample && !commentedOut)
                {
                    activeEnvKeys.Add(key);
                }
            }
        }
    }

    private static IEnumerable<string> ResolveConcreteKeys(JsonElement entry, string primaryKey)
    {
        if (entry.TryGetProperty("keys", out JsonElement keysEl) && keysEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in keysEl.EnumerateArray())
            {
                if (item.GetString() is { Length: > 0 } k)
                {
                    yield return k;
                }
            }

            yield break;
        }

        if (!IsPatternKey(primaryKey))
        {
            yield return primaryKey;
        }
    }

    private static bool IsPatternKey(string key) =>
        key.Contains('<', StringComparison.Ordinal) ||
        key.Contains('>', StringComparison.Ordinal) ||
        key.Contains('*', StringComparison.Ordinal) ||
        key.StartsWith("__", StringComparison.Ordinal);

    private static void CollectTextProperty(JsonElement obj, string propName, List<string> target)
    {
        if (obj.TryGetProperty(propName, out JsonElement el) && el.ValueKind == JsonValueKind.String)
        {
            string? val = el.GetString();
            if (!string.IsNullOrWhiteSpace(val))
            {
                target.Add(val);
            }
        }
    }

    private static void CollectStringArray(JsonElement obj, string propName, List<string> target)
    {
        if (obj.TryGetProperty(propName, out JsonElement el) && el.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } val)
                {
                    target.Add(val);
                }
            }
        }
    }
}
