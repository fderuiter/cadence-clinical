using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Cadence.ToolingCore.Security;

namespace Cadence.ToolingCore.Services;

public static partial class SecretsBaselineCleanerService
{
    [GeneratedRegex(@"^[0-9a-f]{40}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha1HexRegex();

    public static bool TryLoadShardedBaseline(
        string repoRoot,
        GitIndexReader? reader,
        out Dictionary<string, HashSet<BaselinedSecretEntry>> baselineByFile)
    {
        baselineByFile = new Dictionary<string, HashSet<BaselinedSecretEntry>>(StringComparer.Ordinal);
        var existingFiles = ListSecretsFiles(repoRoot, reader);
        if (existingFiles.Count == 0)
        {
            return true;
        }

        if (!TryReadSecretsFile(repoRoot, ConfigFile, reader, out string configContent))
        {
            Console.WriteLine($"[ERROR] Secrets baseline config '{ConfigFile}' was not found at '{repoRoot}'.");
            return false;
        }

        try
        {
            if (JsonNode.Parse(configContent) is not JsonObject)
            {
                Console.WriteLine($"[ERROR] Secrets baseline config '{ConfigFile}' must be a JSON object.");
                return false;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ERROR] Secrets baseline config '{ConfigFile}' is invalid JSON: {ex.Message}");
            return false;
        }

        foreach (string relPath in existingFiles)
        {
            if (string.Equals(relPath, ConfigFile, StringComparison.Ordinal))
            {
                continue;
            }

            if (!relPath.EndsWith(ShardSuffix, StringComparison.Ordinal))
            {
                Console.WriteLine($"[ERROR] Unexpected file '{relPath}' under '{SecretsDirectory}/'; expected '{ConfigFile}' or '*{ShardSuffix}'.");
                return false;
            }

            if (!TryReadSecretsFile(repoRoot, relPath, reader, out string shardText))
            {
                Console.WriteLine($"[ERROR] Secrets baseline shard '{relPath}' could not be read.");
                return false;
            }

            JsonObject shardResults;
            try
            {
                if (JsonNode.Parse(shardText) is not JsonObject shardObj ||
                    shardObj["results"] is not JsonObject parsedResults)
                {
                    Console.WriteLine($"[ERROR] Secrets baseline shard '{relPath}' must contain a 'results' JSON object.");
                    return false;
                }

                shardResults = parsedResults;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Secrets baseline shard '{relPath}' is invalid JSON: {ex.Message}");
                return false;
            }

            foreach (var prop in shardResults)
            {
                string filename = prop.Key.Replace('\\', '/');
                if (filename.StartsWith("./", StringComparison.Ordinal))
                {
                    filename = filename[2..];
                }

                if (prop.Value is not JsonArray arr)
                {
                    Console.WriteLine($"[ERROR] Entry '{filename}' in '{relPath}' must be a JSON array.");
                    return false;
                }

                if (!baselineByFile.TryGetValue(filename, out var set))
                {
                    set = [];
                    baselineByFile[filename] = set;
                }

                foreach (var item in arr)
                {
                    if (item is not JsonObject itemObj)
                    {
                        continue;
                    }

                    string? type = itemObj["type"]?.GetValue<string>();
                    string? hashedSecret = itemObj["hashed_secret"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(type) ||
                        string.IsNullOrWhiteSpace(hashedSecret) ||
                        !Sha1HexRegex().IsMatch(hashedSecret))
                    {
                        Console.WriteLine($"[ERROR] Entry '{filename}' in '{relPath}' has an invalid SHA-1 'hashed_secret'.");
                        return false;
                    }

                    set.Add(new BaselinedSecretEntry(type, hashedSecret));
                }
            }
        }

        return true;
    }

    public static bool IsFindingBaselined(
        SecretScanFinding finding,
        IReadOnlyDictionary<string, HashSet<BaselinedSecretEntry>> baselineByFile)
    {
        ArgumentNullException.ThrowIfNull(finding);
        ArgumentNullException.ThrowIfNull(baselineByFile);

        if (string.IsNullOrEmpty(finding.HashedSecret) ||
            !baselineByFile.TryGetValue(finding.FilePath, out var entries))
        {
            return false;
        }

        return entries.Contains(new BaselinedSecretEntry(finding.EffectiveBaselineType, finding.HashedSecret)) ||
               entries.Contains(new BaselinedSecretEntry(finding.PatternName, finding.HashedSecret));
    }

    public static List<SecretScanFinding> FilterUnbaselinedFindings(
        IEnumerable<SecretScanFinding> findings,
        IReadOnlyDictionary<string, HashSet<BaselinedSecretEntry>> baselineByFile)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(baselineByFile);

        return findings
            .Where(finding => !IsFindingBaselined(finding, baselineByFile))
            .ToList();
    }
}
