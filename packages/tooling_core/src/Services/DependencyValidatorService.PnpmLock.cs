using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using Cadence.ToolingCore.Primitives;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    public const string PnpmLockRelativePath = "pnpm-lock.yaml";
    public const string PnpmLockMultiVersionBaselinePath = "baselines/dependencies/pnpm-lock-multi-version.baseline.txt";

    private static readonly string[] PnpmLockBaselineHeader =
    [
        "# pnpm-lock.yaml multi-version package family ratchet baseline.",
        "# One pre-existing multi-version npm package family per line, sorted ordinally. May only shrink.",
        "# Prune resolved entries with CADENCE_UPDATE_BASELINE=1 pnpm cadence check dependencies.",
    ];

    private sealed record ParsedPnpmLockfile(
        Dictionary<string, string> DefaultCatalogVersions,
        List<(string Importer, string PackageName, string Specifier, string ResolvedVersion)> ImporterDependencies,
        Dictionary<string, SortedSet<string>> VersionsByPackage,
        List<string> SnapshotKeysWithPeers);

    private static int ValidatePnpmLockfile(
        RepoSnapshot snapshot,
        Dictionary<string, string>? catalog,
        Dictionary<string, string>? scopedOverrides,
        bool preCommit)
    {
        if (!snapshot.Exists(PnpmLockRelativePath))
        {
            return 0;
        }

        if (!snapshot.TryReadText(PnpmLockRelativePath, out string lockText, out string? readError))
        {
            Console.WriteLine($"[ERROR] Failed to read {PnpmLockRelativePath}: {readError}");
            return 1;
        }

        var parsed = ParsePnpmLockfile(lockText);
        int errors = 0;

        if (catalog is not null)
        {
            errors += ValidateLockfileCatalogPeerAlignment(parsed, catalog, scopedOverrides);
        }

        errors += ValidateLockfileMultiVersionRatchet(snapshot, parsed.VersionsByPackage, preCommit);
        return errors;
    }

    private static ParsedPnpmLockfile ParsePnpmLockfile(string lockText)
    {
        var catalogVersions = new Dictionary<string, string>(StringComparer.Ordinal);
        var importerDeps = new List<(string Importer, string PackageName, string Specifier, string ResolvedVersion)>();
        var versionsByPackage = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var snapshotKeysWithPeers = new List<string>();

        string topSection = string.Empty;
        bool inDefaultCatalog = false;
        string? currentCatalogPkg = null;
        string currentImporter = string.Empty;
        bool inImporterDepGroup = false;
        string? currentImporterPkg = null;
        string? currentImporterSpecifier = null;

        foreach (string rawLine in GitIndexReader.SplitLines(lockText))
        {
            if (rawLine.Length == 0)
            {
                continue;
            }

            int indent = CountLeadingSpaces(rawLine);
            string trimmed = rawLine.AsSpan(indent).TrimEnd().ToString();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            if (indent == 0)
            {
                topSection = ExtractYamlSectionHeader(trimmed);
                inDefaultCatalog = false;
                currentCatalogPkg = null;
                currentImporter = string.Empty;
                inImporterDepGroup = false;
                currentImporterPkg = null;
                continue;
            }

            switch (topSection)
            {
                case "catalogs":
                    ParseLockfileCatalogLine(indent, trimmed, ref inDefaultCatalog, ref currentCatalogPkg, catalogVersions);
                    break;
                case "importers":
                    ParseLockfileImporterLine(
                        indent,
                        trimmed,
                        ref currentImporter,
                        ref inImporterDepGroup,
                        ref currentImporterPkg,
                        ref currentImporterSpecifier,
                        importerDeps);
                    break;
                case "packages":
                    if (indent == 2 && TryExtractYamlMappingKey(trimmed, out string pkgEntryKey) &&
                        TrySplitPackageNameAndVersion(pkgEntryKey, out string pkgName, out string pkgVer))
                    {
                        if (!versionsByPackage.TryGetValue(pkgName, out var vers))
                        {
                            vers = new SortedSet<string>(StringComparer.Ordinal);
                            versionsByPackage[pkgName] = vers;
                        }

                        vers.Add(pkgVer);
                    }

                    break;
                case "snapshots":
                    if (indent == 2 && TryExtractYamlMappingKey(trimmed, out string snapKey) &&
                        snapKey.Contains('(', StringComparison.Ordinal))
                    {
                        snapshotKeysWithPeers.Add(snapKey);
                    }

                    break;
            }
        }

        return new ParsedPnpmLockfile(catalogVersions, importerDeps, versionsByPackage, snapshotKeysWithPeers);
    }

    private static void ParseLockfileCatalogLine(
        int indent,
        string trimmed,
        ref bool inDefaultCatalog,
        ref string? currentCatalogPkg,
        Dictionary<string, string> catalogVersions)
    {
        if (indent == 2)
        {
            inDefaultCatalog = string.Equals(trimmed, "default:", StringComparison.Ordinal);
            currentCatalogPkg = null;
            return;
        }

        if (!inDefaultCatalog)
        {
            return;
        }

        if (indent == 4 && TryExtractYamlMappingKey(trimmed, out string pkgKey))
        {
            currentCatalogPkg = pkgKey;
            return;
        }

        if (indent == 6 &&
            currentCatalogPkg is not null &&
            YamlPrimitives.TrySplitMapping(trimmed, out string field, out string val) &&
            string.Equals(field, "version", StringComparison.Ordinal))
        {
            catalogVersions[currentCatalogPkg] = ExtractBaseVersionBeforePeers(YamlPrimitives.UnquoteScalar(val));
        }
    }

    private static void ParseLockfileImporterLine(
        int indent,
        string trimmed,
        ref string currentImporter,
        ref bool inImporterDepGroup,
        ref string? currentImporterPkg,
        ref string? currentImporterSpecifier,
        List<(string Importer, string PackageName, string Specifier, string ResolvedVersion)> importerDeps)
    {
        if (indent == 2 && TryExtractYamlMappingKey(trimmed, out string importerKey))
        {
            currentImporter = importerKey;
            inImporterDepGroup = false;
            currentImporterPkg = null;
            return;
        }

        if (indent == 4 && TryExtractYamlMappingKey(trimmed, out string groupKey))
        {
            inImporterDepGroup = DependencySections.Contains(groupKey, StringComparer.Ordinal);
            currentImporterPkg = null;
            return;
        }

        if (!inImporterDepGroup)
        {
            return;
        }

        if (indent == 6 && TryExtractYamlMappingKey(trimmed, out string depName))
        {
            currentImporterPkg = depName;
            currentImporterSpecifier = null;
            return;
        }

        if (indent == 8 &&
            currentImporterPkg is not null &&
            YamlPrimitives.TrySplitMapping(trimmed, out string field, out string rawVal))
        {
            string val = YamlPrimitives.UnquoteScalar(rawVal);
            if (string.Equals(field, "specifier", StringComparison.Ordinal))
            {
                currentImporterSpecifier = val;
            }
            else if (string.Equals(field, "version", StringComparison.Ordinal))
            {
                importerDeps.Add((
                    currentImporter,
                    currentImporterPkg,
                    currentImporterSpecifier ?? string.Empty,
                    ExtractBaseVersionBeforePeers(val)));
            }
        }
    }

    private static int ValidateLockfileCatalogPeerAlignment(
        ParsedPnpmLockfile parsed,
        Dictionary<string, string> catalog,
        Dictionary<string, string>? scopedOverrides)
    {
        int errors = 0;

        foreach (var (importer, pkgName, specifier, resolvedVersion) in parsed.ImporterDependencies)
        {
            if (!catalog.ContainsKey(pkgName))
            {
                continue;
            }

            if (!string.Equals(specifier, "catalog:", StringComparison.Ordinal))
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {PnpmLockRelativePath} importer '{importer}' resolves catalog package '{pkgName}' with non-catalog specifier '{specifier}'; run 'pnpm install' after setting \"catalog:\".");
                errors++;
                continue;
            }

            if (parsed.DefaultCatalogVersions.TryGetValue(pkgName, out string? expectedVer) &&
                !string.Equals(resolvedVersion, expectedVer, StringComparison.Ordinal))
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {PnpmLockRelativePath} importer '{importer}' resolves catalog package '{pkgName}' to '{resolvedVersion}' instead of catalog version '{expectedVer}'.");
                errors++;
            }
        }

        var reportedPeerSplits = new HashSet<string>(StringComparer.Ordinal);
        foreach (string snapKey in parsed.SnapshotKeysWithPeers)
        {
            int firstParen = snapKey.IndexOf('(');
            if (firstParen < 0)
            {
                continue;
            }

            foreach (var (peerPkg, peerVer) in ExtractPeerTokens(snapKey.AsSpan(firstParen)))
            {
                if (!parsed.DefaultCatalogVersions.TryGetValue(peerPkg, out string? catalogVer) ||
                    string.Equals(peerVer, catalogVer, StringComparison.Ordinal) ||
                    IsScopedOverridePermitted(peerPkg, peerVer, scopedOverrides))
                {
                    continue;
                }

                string splitId = $"{peerPkg}@{peerVer}";
                if (reportedPeerSplits.Add(splitId))
                {
                    Console.WriteLine(
                        $"[DEPENDENCY VIOLATION] {PnpmLockRelativePath} resolves catalog package '{peerPkg}' to split peer version '{peerVer}' (for example in '{snapKey}', expected catalog '{catalogVer}'); add \"{peerPkg}\": \"catalog:\" to the consuming workspace package.json and refresh pnpm-lock.yaml.");
                    errors++;
                }
            }
        }

        return errors;
    }

    private static bool IsScopedOverridePermitted(
        string peerPkg,
        string peerVersion,
        Dictionary<string, string>? scopedOverrides)
    {
        if (scopedOverrides is null)
        {
            return false;
        }

        string suffix = $">{peerPkg}";
        foreach (var (overrideKey, overrideSpec) in scopedOverrides)
        {
            if (!overrideKey.EndsWith(suffix, StringComparison.Ordinal))
            {
                continue;
            }

            string cleanSpec = overrideSpec.TrimStart('^', '~', '=', ' ');
            string majorPrefix = cleanSpec.Split('.')[0] + ".";
            if (peerVersion.StartsWith(majorPrefix, StringComparison.Ordinal) ||
                string.Equals(peerVersion, cleanSpec, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static List<(string PackageName, string Version)> ExtractPeerTokens(ReadOnlySpan<char> peersSlice)
    {
        var tokens = new List<(string PackageName, string Version)>();
        int i = 0;
        while (i < peersSlice.Length)
        {
            if (peersSlice[i] is not ('(' or ')'))
            {
                i++;
                continue;
            }

            int tokenStart = i + 1;
            if (tokenStart >= peersSlice.Length || peersSlice[tokenStart] is '(' or ')')
            {
                i++;
                continue;
            }

            int tokenEnd = tokenStart;
            while (tokenEnd < peersSlice.Length && peersSlice[tokenEnd] is not ('(' or ')'))
            {
                tokenEnd++;
            }

            string candidate = peersSlice[tokenStart..tokenEnd].ToString();
            if (TrySplitPackageNameAndVersion(candidate, out string pkgName, out string ver))
            {
                tokens.Add((pkgName, ver));
            }

            i = tokenEnd;
        }

        return tokens;
    }

    private static int ValidateLockfileMultiVersionRatchet(
        RepoSnapshot snapshot,
        Dictionary<string, SortedSet<string>> versionsByPackage,
        bool preCommit)
    {
        List<string> baselineEntries = [];
        if (snapshot.Exists(PnpmLockMultiVersionBaselinePath))
        {
            if (!snapshot.TryReadText(PnpmLockMultiVersionBaselinePath, out string baselineText, out string? readError))
            {
                Console.WriteLine($"[ERROR] Failed to read {PnpmLockMultiVersionBaselinePath}: {readError}");
                return 1;
            }

            baselineEntries = GitIndexReader.SplitLines(baselineText)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith('#'))
                .ToList();
        }

        var actualMultiFamilies = versionsByPackage
            .Where(kv => kv.Value.Count > 1)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => (Name: kv.Key, Versions: string.Join(", ", kv.Value)))
            .ToList();

        var baselineSet = new HashSet<string>(baselineEntries, StringComparer.Ordinal);
        var actualNames = new HashSet<string>(actualMultiFamilies.Select(x => x.Name), StringComparer.Ordinal);

        int errors = 0;
        for (int idx = 1; idx < baselineEntries.Count; idx++)
        {
            if (string.CompareOrdinal(baselineEntries[idx - 1], baselineEntries[idx]) >= 0)
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {PnpmLockMultiVersionBaselinePath} must keep unique entries sorted ordinally ('{baselineEntries[idx - 1]}' vs '{baselineEntries[idx]}').");
                errors++;
                break;
            }
        }

        foreach (var (familyName, versions) in actualMultiFamilies)
        {
            if (!baselineSet.Contains(familyName))
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {PnpmLockRelativePath} introduces unbaselined multi-version package family '{familyName}' ([{versions}]); deduplicate peer/transitive versions or ratchet {PnpmLockMultiVersionBaselinePath} with a 'Baseline-Growth: {PnpmLockMultiVersionBaselinePath} +<count> - <reason>' trailer.");
                errors++;
            }
        }

        var staleFamilies = baselineEntries.Where(entry => !actualNames.Contains(entry)).ToList();
        if (staleFamilies.Count > 0)
        {
            bool updateBaseline = !preCommit &&
                                  string.Equals(Environment.GetEnvironmentVariable("CADENCE_UPDATE_BASELINE"), "1", StringComparison.Ordinal);
            if (updateBaseline)
            {
                WritePnpmLockMultiVersionBaseline(snapshot.RepoRoot, actualMultiFamilies.Select(x => x.Name));
                Console.WriteLine(
                    $"✔ Pruned {staleFamilies.Count} resolved multi-version family entr{(staleFamilies.Count == 1 ? "y" : "ies")} from '{PnpmLockMultiVersionBaselinePath}'.");
            }
            else
            {
                foreach (string stale in staleFamilies)
                {
                    Console.WriteLine(
                        $"[DEPENDENCY VIOLATION] {PnpmLockMultiVersionBaselinePath} retains resolved package family '{stale}'; shrink the baseline (or run 'CADENCE_UPDATE_BASELINE=1 pnpm cadence check dependencies').");
                    errors++;
                }
            }
        }

        return errors;
    }

    private static void WritePnpmLockMultiVersionBaseline(string repoRoot, IEnumerable<string> families)
    {
        string fullPath = Path.Combine(repoRoot, PnpmLockMultiVersionBaselinePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var sb = new StringBuilder();
        foreach (string header in PnpmLockBaselineHeader)
        {
            sb.Append(header).Append('\n');
        }

        foreach (string family in families.Order(StringComparer.Ordinal))
        {
            sb.Append(family).Append('\n');
        }

        File.WriteAllText(fullPath, sb.ToString(), WorkspacePrimitives.StrictUtf8);
    }

    private static int CountLeadingSpaces(string line)
    {
        int i = 0;
        while (i < line.Length && line[i] == ' ')
        {
            i++;
        }

        return i;
    }

    private static string ExtractYamlSectionHeader(string trimmed)
    {
        int colon = trimmed.IndexOf(':');
        return colon <= 0 ? string.Empty : YamlPrimitives.UnquoteScalar(trimmed[..colon]);
    }

    private static bool TryExtractYamlMappingKey(string trimmed, out string key)
    {
        key = string.Empty;
        if (!trimmed.EndsWith(':'))
        {
            return false;
        }

        key = YamlPrimitives.UnquoteScalar(trimmed[..^1].Trim());
        return key.Length > 0;
    }

    private static string ExtractBaseVersionBeforePeers(string rawVersion)
    {
        int paren = rawVersion.IndexOf('(');
        return paren < 0 ? rawVersion : rawVersion[..paren];
    }

    private static bool TrySplitPackageNameAndVersion(string spec, out string packageName, out string version)
    {
        packageName = string.Empty;
        version = string.Empty;
        if (spec.Length < 3)
        {
            return false;
        }

        int searchStart = spec[0] == '@' ? 1 : 0;
        int atIdx = spec.IndexOf('@', searchStart);
        if (atIdx <= searchStart || atIdx >= spec.Length - 1)
        {
            return false;
        }

        packageName = spec[..atIdx];
        version = spec[(atIdx + 1)..];
        return true;
    }
}
