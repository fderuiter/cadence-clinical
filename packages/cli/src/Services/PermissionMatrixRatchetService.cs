using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.Security.Rbac;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services;

/// <summary>
/// Native-AOT-safe static role-to-permission grant inventory ratchet (<c>permission-matrix</c> gate).
/// Inventories <see cref="PermissionMatrix.ROLE_PERMISSIONS"/> alongside literal <c>Grant(...)</c> calls in
/// <c>packages/security/src/Rbac</c> and <c>apps/</c> (or staged blobs in <c>--pre-commit</c>) without dynamic
/// reflection, and rejects any unbaselined grant addition or unremoved stale grant against the owner-sharded
/// <see cref="BaselineDirectory"/> directory.
/// </summary>
public static partial class PermissionMatrixRatchetService
{
    public const string BaselineDirectory =
        "tests/Cadence.ArchitectureTests/ArchitectureBaselines/permission-matrix";

    public const string LegacyMonolithicBaselinePath =
        "tests/Cadence.ArchitectureTests/ArchitectureBaselines/permission-matrix.baseline.txt";

    public const string ShardExtension = ".baseline.txt";

    public static readonly IReadOnlyList<string> DefaultBaselineHeader =
    [
        "# Static RBAC role-to-permission grant inventory baseline shard (PermissionMatrix.ROLE_PERMISSIONS).",
        "# One canonical grant per line: role|resource|action. Sorted ordinally. Shards may only shrink and empty shards are deleted.",
        "# Regenerate with CADENCE_UPDATE_BASELINE=1 (see tests/Cadence.ArchitectureTests/Architecture/PermissionMatrixSentinelTests.cs).",
    ];

    private const string Tag = "[PERMISSION MATRIX]";

    private static readonly Dictionary<string, string> RoleConstantLookup = new(StringComparer.Ordinal)
    {
        ["ROLE_CRA"] = RoleNormalization.ROLE_CRA,
        ["ROLE_DATA_MANAGER"] = RoleNormalization.ROLE_DATA_MANAGER,
        ["ROLE_SITE_INVESTIGATOR"] = RoleNormalization.ROLE_SITE_INVESTIGATOR,
        ["ROLE_AUDITOR"] = RoleNormalization.ROLE_AUDITOR,
        ["ROLE_SPONSOR_ADMIN"] = RoleNormalization.ROLE_SPONSOR_ADMIN,
        ["ROLE_SYSADMIN"] = RoleNormalization.ROLE_SYSADMIN,
        ["ROLE_SPONSOR_DESIGNER"] = RoleNormalization.ROLE_SPONSOR_DESIGNER,
        ["ROLE_SPONSOR_DM"] = RoleNormalization.ROLE_SPONSOR_DM,
        ["ROLE_SPONSOR_MM"] = RoleNormalization.ROLE_SPONSOR_MM,
        ["ROLE_SPONSOR_STATISTICIAN"] = RoleNormalization.ROLE_SPONSOR_STATISTICIAN,
        ["ROLE_INVESTIGATOR"] = RoleNormalization.ROLE_INVESTIGATOR,
        ["ROLE_CRC"] = RoleNormalization.ROLE_CRC,
        ["ROLE_CRA_CANONICAL"] = RoleNormalization.ROLE_CRA_CANONICAL,
        ["ROLE_SUBJECT"] = RoleNormalization.ROLE_SUBJECT,
        ["ROLE_AUDITOR_CANONICAL"] = RoleNormalization.ROLE_AUDITOR_CANONICAL,
        ["ROLE_EXTERNAL_MONITOR"] = RoleNormalization.ROLE_EXTERNAL_MONITOR,
        ["ROLE_REVIEWER"] = RoleNormalization.ROLE_REVIEWER,
        ["ROLE_FINANCE_OFFICER"] = RoleNormalization.ROLE_FINANCE_OFFICER,
        ["ROLE_PHARMACIST"] = RoleNormalization.ROLE_PHARMACIST,
        ["ROLE_UNBLINDED_STATISTICIAN"] = RoleNormalization.ROLE_UNBLINDED_STATISTICIAN,
        ["ROLE_IDMC"] = RoleNormalization.ROLE_IDMC,
        ["ROLE_EMERGENCY_UNBLINDER"] = RoleNormalization.ROLE_EMERGENCY_UNBLINDER,
        ["ROLE_PRINCIPAL_INVESTIGATOR"] = RoleNormalization.ROLE_PRINCIPAL_INVESTIGATOR,
        ["ROLE_AUTHORIZED_ER_PHYSICIAN"] = RoleNormalization.ROLE_AUTHORIZED_ER_PHYSICIAN,
        ["ROLE_LEAD_INVESTIGATOR"] = RoleNormalization.ROLE_LEAD_INVESTIGATOR,
        ["EtmfServiceRole"] = PermissionMatrix.EtmfServiceRole,
        ["CecChairRole"] = PermissionMatrix.CecChairRole,
    };

    /// <summary>Extracts the owner resource-domain shard key from a canonical <c>role|resource|action</c> grant.</summary>
    public static string ExtractResourceDomain(string grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        int firstPipe = grant.IndexOf('|', StringComparison.Ordinal);
        int secondPipe = firstPipe >= 0 ? grant.IndexOf('|', firstPipe + 1) : -1;
        if (firstPipe <= 0 || secondPipe <= firstPipe + 1 || secondPipe == grant.Length - 1)
        {
            throw new FormatException($"Expected 'role|resource|action' grant entry, got '{grant}'.");
        }

        string resource = grant[(firstPipe + 1)..secondPipe];
        int underscore = resource.IndexOf('_', StringComparison.Ordinal);
        return underscore > 0 ? resource[..underscore] : resource;
    }

    public static string ShardRelativePath(string resourceDomain) =>
        $"{BaselineDirectory}/{resourceDomain}{ShardExtension}";

    /// <summary>
    /// Verifies static role-to-permission grants against <see cref="BaselineDirectory"/> in <paramref name="repoRoot"/>.
    /// Returns <c>0</c> when clean and <c>1</c> when the legacy monolithic baseline exists, shards are missing/malformed,
    /// or the inventory contains stale entries or unbaselined grants.
    /// </summary>
    public static int Check(
        string repoRoot,
        bool preCommit = false,
        GitIndexReader? indexReader = null)
    {
        if (!TryReadBaselineShards(repoRoot, preCommit, indexReader, out var baseline, out string? error))
        {
            Console.WriteLine($"{Tag} [ERROR] {error}");
            return 1;
        }

        var actual = InventoryGrants(repoRoot, preCommit, indexReader);

        var (added, stale) = Compare(actual, baseline);
        if (added.Count == 0 && stale.Count == 0)
        {
            Console.WriteLine($"{Tag} ✔ {actual.Count} static role-to-permission grant(s) match {BaselineDirectory}/.");
            return 0;
        }

        if (added.Count > 0)
        {
            Console.WriteLine($"{Tag} [ERROR] {added.Count} unbaselined role-to-permission grant(s) not in {BaselineDirectory}/:");
            foreach (string grant in added.Take(25))
            {
                Console.WriteLine($"  + {grant}");
            }

            if (added.Count > 25)
            {
                Console.WriteLine($"  ... and {added.Count - 25} more");
            }

            Console.WriteLine(
                $"{Tag} Remediation: Evaluate clinical authority and capability grants through the central kernel " +
                "policy evaluator (AuthorityEvaluator / Capability grants in the kernel command pipeline, " +
                "CLINICAL_KERNEL_SPECIFICATION.md §4 and ADR-2600) rather than adding static role-to-permission " +
                "entries to PermissionMatrix.");
        }

        if (stale.Count > 0)
        {
            Console.WriteLine($"{Tag} [ERROR] {stale.Count} stale baseline grant(s) no longer exist in PermissionMatrix; remove them from {BaselineDirectory}/:");
            foreach (string grant in stale.Take(25))
            {
                Console.WriteLine($"  - {grant}");
            }

            if (stale.Count > 25)
            {
                Console.WriteLine($"  ... and {stale.Count - 25} more");
            }
        }

        return 1;
    }

    /// <summary>Writes owner-sharded baseline files under <paramref name="baselineDirectory"/> and deletes empty shards.</summary>
    public static void WriteShards(
        IEnumerable<string> grants,
        string baselineDirectory,
        IReadOnlyList<string>? headerLines = null)
    {
        var header = headerLines ?? DefaultBaselineHeader;
        var grouped = grants
            .Distinct(StringComparer.Ordinal)
            .GroupBy(ExtractResourceDomain, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Order(StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);

        if (Directory.Exists(baselineDirectory))
        {
            foreach (string existingShard in Directory.GetFiles(baselineDirectory, "*" + ShardExtension, SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(existingShard);
                string domain = fileName[..^ShardExtension.Length];
                if (!grouped.TryGetValue(domain, out var shardEntries) || shardEntries.Count == 0)
                {
                    File.Delete(existingShard);
                }
            }
        }

        foreach (var (domain, shardEntries) in grouped.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (shardEntries.Count == 0)
            {
                continue;
            }

            Directory.CreateDirectory(baselineDirectory);
            File.WriteAllText(
                Path.Combine(baselineDirectory, domain + ShardExtension),
                string.Join("\n", header.Concat(shardEntries)) + "\n");
        }
    }

    /// <summary>Reads all baseline entries across every shard in <paramref name="baselineDirectory"/>.</summary>
    public static IReadOnlyList<string> ReadBaselineShards(string baselineDirectory)
    {
        if (!Directory.Exists(baselineDirectory))
        {
            return [];
        }

        return Directory.EnumerateFiles(baselineDirectory, "*" + ShardExtension, SearchOption.TopDirectoryOnly)
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .SelectMany(path => ParseBaselineLines(File.ReadAllText(path)))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Returns the canonical sorted <c>role|resource|action</c> triples from <see cref="PermissionMatrix.ROLE_PERMISSIONS"/>.</summary>
    public static IReadOnlyList<string> GetRuntimeGrants()
    {
        var grants = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (role, resources) in PermissionMatrix.ROLE_PERMISSIONS)
        {
            string normalizedRole = role.Trim().ToLowerInvariant();
            foreach (var (resource, actions) in resources)
            {
                string normalizedResource = resource.Trim().ToLowerInvariant();
                foreach (string action in actions)
                {
                    string normalizedAction = action.Trim().ToLowerInvariant();
                    grants.Add($"{normalizedRole}|{normalizedResource}|{normalizedAction}");
                }
            }
        }

        return [.. grants];
    }

    /// <summary>
    /// Inventories runtime <see cref="PermissionMatrix.ROLE_PERMISSIONS"/> unioned with any literal <c>Grant(...)</c>
    /// statements found in <c>packages/security/src/Rbac</c> or <c>apps/</c> under <paramref name="repoRoot"/> so
    /// uncompiled source edits or shadow grants fail immediately even before rebuilding the Native AOT CLI binary.
    /// </summary>
    public static IReadOnlyList<string> InventoryGrants(
        string repoRoot,
        bool preCommit = false,
        GitIndexReader? indexReader = null)
    {
        var grants = new SortedSet<string>(GetRuntimeGrants(), StringComparer.Ordinal);
        var reader = GitIndexReader.ResolvePreCommitReader(repoRoot, preCommit, indexReader, out var ownedReader);
        using (ownedReader)
        {
            if (preCommit && reader is { HasAuthoritativeIndex: true })
            {
                foreach (string relPath in reader.Paths)
                {
                    if (!IsRbacScanCandidate(relPath))
                    {
                        continue;
                    }

                    if (reader.TryReadText(relPath, out string content))
                    {
                        foreach (string grant in ExtractDirectSourceGrants(content))
                        {
                            grants.Add(grant);
                        }
                    }
                }

                return [.. grants];
            }
        }

        foreach (string dirName in new[] { Path.Combine(repoRoot, "packages", "security", "src", "Rbac"), Path.Combine(repoRoot, "apps") })
        {
            if (!Directory.Exists(dirName))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dirName, "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/", StringComparison.Ordinal) || normalized.Contains("/obj/", StringComparison.Ordinal))
                {
                    continue;
                }

                string content;
                try
                {
                    content = File.ReadAllText(file);
                }
                catch (IOException)
                {
                    continue;
                }

                foreach (string grant in ExtractDirectSourceGrants(content))
                {
                    grants.Add(grant);
                }
            }
        }

        return [.. grants];
    }

    /// <summary>Extracts literal and <c>RoleNormalization.ROLE_*</c> <c>Grant(role, resource, actions...)</c> triples from C# source.</summary>
    public static IReadOnlyList<string> ExtractDirectSourceGrants(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return [];
        }

        var discovered = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match match in GrantCallRegex().Matches(source))
        {
            string? role = ResolveRoleToken(match.Groups["role"].Value);
            if (string.IsNullOrEmpty(role))
            {
                continue;
            }

            string resource = match.Groups["resource"].Value.Trim().ToLowerInvariant();
            string actionsList = match.Groups["actions"].Value;
            foreach (Match actionMatch in QuotedLiteralRegex().Matches(actionsList))
            {
                string action = actionMatch.Groups["val"].Value.Trim().ToLowerInvariant();
                if (action.Length > 0)
                {
                    discovered.Add($"{role}|{resource}|{action}");
                }
            }
        }

        return [.. discovered];
    }

    /// <summary>Compares actual grants against baseline grants.</summary>
    public static (IReadOnlyList<string> Added, IReadOnlyList<string> Stale) Compare(
        IEnumerable<string> actual,
        IEnumerable<string> baseline)
    {
        var actualSet = new SortedSet<string>(actual, StringComparer.Ordinal);
        var baselineSet = new SortedSet<string>(baseline, StringComparer.Ordinal);

        return (
            [.. actualSet.Except(baselineSet, StringComparer.Ordinal)],
            [.. baselineSet.Except(actualSet, StringComparer.Ordinal)]);
    }

    public static IReadOnlyList<string> ParseBaselineLines(string content) =>
        [.. content.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))];

    private static bool TryReadBaselineShards(
        string repoRoot,
        bool preCommit,
        GitIndexReader? indexReader,
        out IReadOnlyList<string> entries,
        out string? error)
    {
        var shards = new List<(string Domain, string Content)>();
        var reader = GitIndexReader.ResolvePreCommitReader(repoRoot, preCommit, indexReader, out var ownedReader);
        using (ownedReader)
        {
            if (preCommit && reader is { HasAuthoritativeIndex: true })
            {
                if (reader.Paths.Contains(LegacyMonolithicBaselinePath, StringComparer.Ordinal))
                {
                    entries = [];
                    error = $"Legacy monolithic baseline '{LegacyMonolithicBaselinePath}' must not exist; use sharded '{BaselineDirectory}/' files.";
                    return false;
                }

                string prefix = BaselineDirectory + "/";
                foreach (string relPath in reader.Paths.OrderBy(p => p, StringComparer.Ordinal))
                {
                    if (!relPath.StartsWith(prefix, StringComparison.Ordinal) ||
                        !relPath.EndsWith(ShardExtension, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string fileName = relPath[prefix.Length..];
                    if (fileName.Contains('/', StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (reader.TryReadText(relPath, out string stagedText))
                    {
                        shards.Add((fileName[..^ShardExtension.Length], stagedText));
                    }
                }
            }
            else
            {
                string legacyFullPath = Path.Combine(repoRoot, LegacyMonolithicBaselinePath);
                if (File.Exists(legacyFullPath))
                {
                    entries = [];
                    error = $"Legacy monolithic baseline '{LegacyMonolithicBaselinePath}' must not exist; use sharded '{BaselineDirectory}/' files.";
                    return false;
                }

                string dirPath = Path.Combine(repoRoot, BaselineDirectory);
                if (Directory.Exists(dirPath))
                {
                    foreach (string fullPath in Directory.EnumerateFiles(dirPath, "*" + ShardExtension, SearchOption.TopDirectoryOnly)
                        .OrderBy(Path.GetFileName, StringComparer.Ordinal))
                    {
                        string fileName = Path.GetFileName(fullPath);
                        shards.Add((fileName[..^ShardExtension.Length], File.ReadAllText(fullPath)));
                    }
                }
            }
        }

        if (shards.Count == 0)
        {
            entries = [];
            error = $"Required baseline directory '{BaselineDirectory}/' was not found or contains no '*{ShardExtension}' shards.";
            return false;
        }

        var collected = new List<string>();
        foreach (var (domain, content) in shards)
        {
            var lines = ParseBaselineLines(content);
            if (lines.Count == 0)
            {
                entries = [];
                error = $"Empty baseline shard '{BaselineDirectory}/{domain}{ShardExtension}' must be deleted.";
                return false;
            }

            foreach (string line in lines)
            {
                string actualDomain;
                try
                {
                    actualDomain = ExtractResourceDomain(line);
                }
                catch (FormatException ex)
                {
                    entries = [];
                    error = $"Malformed entry in '{BaselineDirectory}/{domain}{ShardExtension}': {ex.Message}";
                    return false;
                }

                if (!string.Equals(actualDomain, domain, StringComparison.Ordinal))
                {
                    entries = [];
                    error = $"Grant '{line}' in '{BaselineDirectory}/{domain}{ShardExtension}' belongs in '{actualDomain}{ShardExtension}'.";
                    return false;
                }

                collected.Add(line);
            }
        }

        entries = [.. collected.Order(StringComparer.Ordinal)];
        error = null;
        return true;
    }

    private static bool IsRbacScanCandidate(string relativePath)
    {
        string normalized = relativePath.Replace('\\', '/');
        return normalized.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
               (normalized.StartsWith("packages/security/src/Rbac/", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("apps/", StringComparison.OrdinalIgnoreCase));
    }

    private static string? ResolveRoleToken(string rawRoleToken)
    {
        string trimmed = rawRoleToken.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed[1..^1].Trim().ToLowerInvariant();
        }

        int dotIndex = trimmed.LastIndexOf('.');
        string symbol = dotIndex >= 0 ? trimmed[(dotIndex + 1)..] : trimmed;
        return RoleConstantLookup.TryGetValue(symbol, out string? resolved)
            ? resolved.ToLowerInvariant()
            : null;
    }

    [GeneratedRegex(
        @"\bGrant\s*\(\s*(?<role>""[^""]+""|(?:RoleNormalization\.|PermissionMatrix\.)?[A-Za-z0-9_]+)\s*,\s*""(?<resource>[^""]+)""\s*,\s*(?<actions>(?:""[^""]+""\s*,?\s*)+)\)",
        RegexOptions.CultureInvariant)]
    private static partial Regex GrantCallRegex();

    [GeneratedRegex(@"""(?<val>[^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedLiteralRegex();
}
