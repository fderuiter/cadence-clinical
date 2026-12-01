using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.ToolingCore.Primitives;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    [GeneratedRegex(@"\((?<pkg>@?[a-z0-9._-]+(?:/[a-z0-9._-]+)?)@(?<ver>[0-9][^\(\)\s]*)", RegexOptions.CultureInvariant)]
    private static partial Regex LockfilePeerTupleRegex();

    private static int ValidatePnpmLockfile(
        RepoSnapshot snapshot,
        Dictionary<string, string>? workspaceCatalog)
    {
        if (!snapshot.TryReadBytes(PnpmLockRelativePath, out byte[] bytes, out string? readError))
        {
            Console.WriteLine($"[ERROR] Failed to read {PnpmLockRelativePath}: {readError}");
            return 1;
        }

        if (!WorkspacePrimitives.TryDecodeStrictUtf8(WorkspacePrimitives.StripBom(bytes), out string lockText))
        {
            Console.WriteLine($"[ERROR] {PnpmLockRelativePath} contains invalid UTF-8 byte sequences.");
            return 1;
        }

        var lockCatalogVersions = new Dictionary<string, string>(StringComparer.Ordinal);
        var scopedOverrideTargets = new HashSet<string>(StringComparer.Ordinal);
        var packageVersionsByFamily = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var peerDrifts = new HashSet<string>(StringComparer.Ordinal);

        string currentSection = string.Empty;
        string currentCatalogPkg = string.Empty;
        string currentImporter = string.Empty;
        string currentImporterDep = string.Empty;

        foreach (string rawLine in GitIndexReader.SplitLines(lockText))
        {
            if (rawLine.Length == 0 || rawLine.TrimStart().StartsWith('#'))
            {
                continue;
            }

            if (!char.IsWhiteSpace(rawLine[0]))
            {
                string header = YamlPrimitives.StripLineComment(rawLine).Trim();
                currentSection = header.EndsWith(':') ? header[..^1].Trim() : header;
                currentCatalogPkg = string.Empty;
                currentImporter = string.Empty;
                currentImporterDep = string.Empty;
                continue;
            }

            int indent = 0;
            while (indent < rawLine.Length && rawLine[indent] == ' ')
            {
                indent++;
            }

            string trimmed = YamlPrimitives.StripLineComment(rawLine).Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            switch (currentSection)
            {
                case "catalogs":
                    if (indent == 4 && trimmed.EndsWith(':'))
                    {
                        currentCatalogPkg = YamlPrimitives.UnquoteScalar(trimmed[..^1].Trim());
                    }
                    else if (indent == 6 &&
                             currentCatalogPkg.Length > 0 &&
                             YamlPrimitives.TrySplitMapping(trimmed, out string catField, out string catVal) &&
                             string.Equals(catField, "version", StringComparison.Ordinal))
                    {
                        lockCatalogVersions[currentCatalogPkg] = YamlPrimitives.UnquoteScalar(catVal);
                    }

                    break;

                case "overrides":
                    if (indent == 2 && YamlPrimitives.TrySplitMapping(trimmed, out string rawOverrideKey, out _))
                    {
                        string overrideKey = YamlPrimitives.UnquoteScalar(rawOverrideKey);
                        int arrow = overrideKey.LastIndexOf('>');
                        if (arrow > 0 && arrow + 1 < overrideKey.Length)
                        {
                            scopedOverrideTargets.Add(overrideKey[(arrow + 1)..].Trim());
                        }
                    }

                    break;

                case "importers":
                    if (indent == 2 && trimmed.EndsWith(':'))
                    {
                        currentImporter = YamlPrimitives.UnquoteScalar(trimmed[..^1].Trim());
                        currentImporterDep = string.Empty;
                    }
                    else if (indent == 6 && trimmed.EndsWith(':'))
                    {
                        currentImporterDep = YamlPrimitives.UnquoteScalar(trimmed[..^1].Trim());
                    }
                    else if (indent == 8 &&
                             YamlPrimitives.TrySplitMapping(trimmed, out string impField, out string impVal) &&
                             string.Equals(impField, "version", StringComparison.Ordinal))
                    {
                        string versionExpr = YamlPrimitives.UnquoteScalar(impVal);
                        CollectCatalogPeerDrifts(
                            $"importers.{currentImporter}.{currentImporterDep}",
                            versionExpr,
                            lockCatalogVersions,
                            scopedOverrideTargets: null,
                            peerDrifts);
                    }

                    break;

                case "packages":
                    if (indent == 2 && trimmed.EndsWith(':'))
                    {
                        string pkgKey = YamlPrimitives.UnquoteScalar(trimmed[..^1].Trim());
                        if (TrySplitLockfilePackageKey(pkgKey, out string family, out string pkgVer))
                        {
                            if (!packageVersionsByFamily.TryGetValue(family, out var versions))
                            {
                                versions = new HashSet<string>(StringComparer.Ordinal);
                                packageVersionsByFamily[family] = versions;
                            }

                            versions.Add(pkgVer);
                        }
                    }

                    break;

                case "snapshots":
                    if (indent == 2 && trimmed.EndsWith(':'))
                    {
                        string snapKey = YamlPrimitives.UnquoteScalar(trimmed[..^1].Trim());
                        CollectCatalogPeerDrifts(
                            $"snapshots.{snapKey}",
                            snapKey,
                            lockCatalogVersions,
                            scopedOverrideTargets,
                            peerDrifts);
                    }

                    break;
            }
        }

        int errors = 0;

        if (workspaceCatalog is not null)
        {
            foreach (string catPkg in workspaceCatalog.Keys.Order(StringComparer.Ordinal))
            {
                if (!lockCatalogVersions.ContainsKey(catPkg))
                {
                    Console.WriteLine(
                        $"[DEPENDENCY VIOLATION] {PnpmLockRelativePath} is missing resolved catalog entry '{catPkg}' declared in pnpm-workspace.yaml; run 'pnpm install' to synchronize.");
                    errors++;
                }
            }
        }

        foreach (string drift in peerDrifts.Order(StringComparer.Ordinal))
        {
            Console.WriteLine(drift);
            errors++;
        }

        if (snapshot.Exists(PnpmMultiVersionBaselinePath))
        {
            errors += ValidateMultiVersionFamilyRatchet(snapshot, packageVersionsByFamily);
        }

        return errors;
    }

    private static void CollectCatalogPeerDrifts(
        string location,
        string expression,
        Dictionary<string, string> lockCatalogVersions,
        HashSet<string>? scopedOverrideTargets,
        HashSet<string> peerDrifts)
    {
        foreach (Match match in LockfilePeerTupleRegex().Matches(expression))
        {
            string peerPkg = match.Groups["pkg"].Value;
            string peerVer = match.Groups["ver"].Value;

            if (!lockCatalogVersions.TryGetValue(peerPkg, out string? expectedVersion))
            {
                continue;
            }

            if (string.Equals(peerVer, expectedVersion, StringComparison.Ordinal))
            {
                continue;
            }

            if (scopedOverrideTargets is not null && scopedOverrideTargets.Contains(peerPkg))
            {
                continue;
            }

            peerDrifts.Add(
                $"[DEPENDENCY VIOLATION] {PnpmLockRelativePath} ({location}) resolves catalog peer '{peerPkg}@{peerVer}' instead of catalog version '{expectedVersion}'; add '\"{peerPkg}\": \"catalog:\"' to the workspace package.json and refresh pnpm-lock.yaml.");
        }
    }

    private static bool TrySplitLockfilePackageKey(string key, out string family, out string version)
    {
        family = string.Empty;
        version = string.Empty;
        int atIndex = key.LastIndexOf('@');
        if (atIndex <= 0 || atIndex + 1 >= key.Length)
        {
            return false;
        }

        family = key[..atIndex];
        version = key[(atIndex + 1)..];
        return true;
    }

    private static int ValidateMultiVersionFamilyRatchet(
        RepoSnapshot snapshot,
        Dictionary<string, HashSet<string>> packageVersionsByFamily)
    {
        if (!snapshot.TryReadText(PnpmMultiVersionBaselinePath, out string baselineContent, out string? readError))
        {
            Console.WriteLine($"[ERROR] Failed to read {PnpmMultiVersionBaselinePath}: {readError}");
            return 1;
        }

        var baselineFamilies = new HashSet<string>(StringComparer.Ordinal);
        int errors = 0;

        foreach (string rawLine in GitIndexReader.SplitLines(baselineContent))
        {
            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (!baselineFamilies.Add(trimmed))
            {
                Console.WriteLine($"[DEPENDENCY VIOLATION] {PnpmMultiVersionBaselinePath} contains duplicate family '{trimmed}'.");
                errors++;
            }
        }

        var actualMultiFamilies = packageVersionsByFamily
            .Where(static kv => kv.Value.Count > 1)
            .Select(static kv => kv.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (string unratcheted in actualMultiFamilies.Except(baselineFamilies, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var versions = packageVersionsByFamily[unratcheted].Order(StringComparer.Ordinal);
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {PnpmLockRelativePath} introduces unratcheted multi-version package family '{unratcheted}' ([{string.Join(", ", versions)}]); align versions via 'catalog:' or pnpm overrides, or record it in {PnpmMultiVersionBaselinePath} with a Baseline-Growth commit trailer.");
            errors++;
        }

        foreach (string stale in baselineFamilies.Except(actualMultiFamilies, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {PnpmMultiVersionBaselinePath} retains resolved single-version or removed family '{stale}'; prune it to ratchet the baseline downward.");
            errors++;
        }

        return errors;
    }
}
