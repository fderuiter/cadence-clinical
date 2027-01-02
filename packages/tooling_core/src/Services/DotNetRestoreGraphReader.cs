#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// Shared Native AOT-safe reader for restored .NET <c>obj/project.assets.json</c> dependency graphs and local NuGet
/// <c>.nuspec</c> SPDX license metadata. Consumed by both <see cref="LicenseComplianceService"/> and
/// <see cref="DotNetSbomGeneratorService"/> so license compliance and CycloneDX 1.6 SBOMs observe the exact same
/// resolved package graph and SPDX classifier.
/// </summary>
internal static partial class DotNetRestoreGraphReader
{
    internal static readonly IEqualityComparer<(string Id, string Version)> PackageKeyComparer =
        new NugetPackageKeyComparer();

    internal sealed class ResolvedNugetPackage(string id, string version, string relativePath, string? sha512)
    {
        public string Id { get; } = id;
        public string Version { get; } = version;
        public string RelativePath { get; } = relativePath;
        public string? Sha512 { get; set; } = sha512;
        public bool UsedInNonTestProject { get; set; }
        public bool UsedInShippedProject { get; set; }
    }

    internal sealed record RestoreGraphReadError(string RelativeAssetsPath, string Message);

    internal sealed class DotNetRestoreGraph(
        IReadOnlyList<string> assetsFiles,
        IReadOnlyDictionary<(string Id, string Version), ResolvedNugetPackage> packages,
        IReadOnlySet<string> packageFolders,
        IReadOnlySet<(string Id, string Version)> directDependencies,
        IReadOnlySet<(string Id, string Version)> shippedDirectDependencies,
        IReadOnlyDictionary<(string Id, string Version), HashSet<(string Id, string Version)>> packageDependencies,
        IReadOnlyList<RestoreGraphReadError> errors)
    {
        public IReadOnlyList<string> AssetsFiles { get; } = assetsFiles;
        public IReadOnlyDictionary<(string Id, string Version), ResolvedNugetPackage> Packages { get; } = packages;
        public IReadOnlySet<string> PackageFolders { get; } = packageFolders;
        public IReadOnlySet<(string Id, string Version)> DirectDependencies { get; } = directDependencies;
        public IReadOnlySet<(string Id, string Version)> ShippedDirectDependencies { get; } = shippedDirectDependencies;
        public IReadOnlyDictionary<(string Id, string Version), HashSet<(string Id, string Version)>> PackageDependencies { get; } = packageDependencies;
        public IReadOnlyList<RestoreGraphReadError> Errors { get; } = errors;
    }

    internal static DotNetRestoreGraph Read(string repoRoot)
    {
        var assetsFiles = FindProjectAssetsFiles(repoRoot);
        var packages = new Dictionary<(string Id, string Version), ResolvedNugetPackage>(PackageKeyComparer);
        var packageFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directDependencies = new HashSet<(string Id, string Version)>(PackageKeyComparer);
        var shippedDirectDependencies = new HashSet<(string Id, string Version)>(PackageKeyComparer);
        var packageDependencies = new Dictionary<(string Id, string Version), HashSet<(string Id, string Version)>>(PackageKeyComparer);
        var errors = new List<RestoreGraphReadError>();

        foreach (string assetsPath in assetsFiles)
        {
            bool isTestProject = IsTestProjectAssetsPath(repoRoot, assetsPath);
            bool isShippedProject = !isTestProject && !IsNonShippedBuildToolAssetsPath(repoRoot, assetsPath);
            ReadProjectAssetsFile(
                repoRoot,
                assetsPath,
                isTestProject,
                isShippedProject,
                packages,
                packageFolders,
                directDependencies,
                shippedDirectDependencies,
                packageDependencies,
                errors);
        }

        return new DotNetRestoreGraph(
            assetsFiles,
            packages,
            packageFolders,
            directDependencies,
            shippedDirectDependencies,
            packageDependencies,
            errors);
    }

    internal static List<string> FindProjectAssetsFiles(string repoRoot)
    {
        var results = new List<string>();
        var stack = new Stack<string>();
        stack.Push(repoRoot);

        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string subDir in subDirs)
            {
                string name = Path.GetFileName(subDir);
                if (name is ".git" or "node_modules" or "bin" or "dist" or ".cadence")
                {
                    continue;
                }

                if (string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
                {
                    string assets = Path.Combine(subDir, "project.assets.json");
                    if (File.Exists(assets))
                    {
                        results.Add(assets);
                    }

                    continue;
                }

                stack.Push(subDir);
            }
        }

        results.Sort(StringComparer.Ordinal);
        return results;
    }

    internal static bool HasAnyDotNetProject(string repoRoot)
    {
        if (File.Exists(Path.Combine(repoRoot, "Cadence.slnx")) ||
            File.Exists(Path.Combine(repoRoot, "Directory.Packages.props")))
        {
            return true;
        }

        return Directory.EnumerateFiles(repoRoot, "*.csproj", SearchOption.AllDirectories)
            .Any(p => !p.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsTestProjectAssetsPath(string repoRoot, string assetsPath)
    {
        string rel = Path.GetRelativePath(repoRoot, assetsPath).Replace('\\', '/');
        if (rel.StartsWith("tests/", StringComparison.OrdinalIgnoreCase) ||
            rel.StartsWith("packages/testing/", StringComparison.OrdinalIgnoreCase) ||
            rel.Contains("/tests/", StringComparison.OrdinalIgnoreCase) ||
            rel.Contains("/packages/testing/", StringComparison.OrdinalIgnoreCase) ||
            rel.Contains("/consumer-tests/", StringComparison.OrdinalIgnoreCase) ||
            rel.Contains("/benchmarks/", StringComparison.OrdinalIgnoreCase) ||
            rel.Contains(".Tests/", StringComparison.OrdinalIgnoreCase) ||
            rel.Contains("UnitTests/", StringComparison.OrdinalIgnoreCase) ||
            rel.Contains("IntegrationTests/", StringComparison.OrdinalIgnoreCase) ||
            rel.Contains("ArchitectureTests/", StringComparison.OrdinalIgnoreCase) ||
            rel.Contains("E2ETests/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return HasIsTestProjectTrue(assetsPath);
    }

    internal static bool IsNonShippedBuildToolAssetsPath(string repoRoot, string assetsPath)
    {
        string rel = Path.GetRelativePath(repoRoot, assetsPath).Replace('\\', '/');
        return rel.StartsWith("packages/tooling_core/src/Cadence.OpenApiExporter/", StringComparison.OrdinalIgnoreCase) ||
               rel.StartsWith("packages/tooling_core/src/Cadence.SchemaDocExporter/", StringComparison.OrdinalIgnoreCase);
    }

    private static void ReadProjectAssetsFile(
        string repoRoot,
        string assetsPath,
        bool isTestProject,
        bool isShippedProject,
        Dictionary<(string Id, string Version), ResolvedNugetPackage> packages,
        HashSet<string> packageFolders,
        HashSet<(string Id, string Version)> directDependencies,
        HashSet<(string Id, string Version)> shippedDirectDependencies,
        Dictionary<(string Id, string Version), HashSet<(string Id, string Version)>> packageDependencies,
        List<RestoreGraphReadError> errors)
    {
        try
        {
            using var stream = File.OpenRead(assetsPath);
            using var doc = JsonDocument.Parse(stream);
            JsonElement root = doc.RootElement;

            ReadPackageFolders(root, packageFolders);
            var localById = ReadLibraries(root, isTestProject, isShippedProject, packages);
            ReadTargets(root, localById, packages, packageDependencies);
            ReadDirectDependencies(root, localById, directDependencies, isShippedProject ? shippedDirectDependencies : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            string relativeAssetsPath = Path.GetRelativePath(repoRoot, assetsPath).Replace('\\', '/');
            errors.Add(new RestoreGraphReadError(relativeAssetsPath, ex.Message));
        }
    }

    private static void ReadPackageFolders(JsonElement root, HashSet<string> packageFolders)
    {
        if (!root.TryGetProperty("packageFolders", out JsonElement foldersEl) ||
            foldersEl.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (JsonProperty folderProp in foldersEl.EnumerateObject())
        {
            if (!string.IsNullOrWhiteSpace(folderProp.Name))
            {
                packageFolders.Add(folderProp.Name);
            }
        }
    }

    private static Dictionary<string, (string Id, string Version)> ReadLibraries(
        JsonElement root,
        bool isTestProject,
        bool isShippedProject,
        Dictionary<(string Id, string Version), ResolvedNugetPackage> packages)
    {
        var localById = new Dictionary<string, (string Id, string Version)>(StringComparer.OrdinalIgnoreCase);

        if (!root.TryGetProperty("libraries", out JsonElement libsEl) ||
            libsEl.ValueKind != JsonValueKind.Object)
        {
            return localById;
        }

        foreach (JsonProperty libProp in libsEl.EnumerateObject())
        {
            if (!libProp.Value.TryGetProperty("type", out JsonElement typeEl) ||
                !string.Equals(typeEl.GetString(), "package", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!TrySplitPackageKey(libProp.Name, out string id, out string version))
            {
                continue;
            }

            string relPath = libProp.Value.TryGetProperty("path", out JsonElement pathEl) &&
                             !string.IsNullOrWhiteSpace(pathEl.GetString())
                ? pathEl.GetString()!
                : $"{id.ToLowerInvariant()}/{version.ToLowerInvariant()}";

            string? sha512 = libProp.Value.TryGetProperty("sha512", out JsonElement shaEl) &&
                             shaEl.ValueKind == JsonValueKind.String
                ? shaEl.GetString()
                : null;

            var key = (id, version);
            if (!packages.TryGetValue(key, out var entry))
            {
                entry = new ResolvedNugetPackage(id, version, relPath, sha512);
                packages[key] = entry;
            }
            else if (string.IsNullOrWhiteSpace(entry.Sha512) && !string.IsNullOrWhiteSpace(sha512))
            {
                entry.Sha512 = sha512;
            }

            if (!isTestProject)
            {
                entry.UsedInNonTestProject = true;
            }

            if (isShippedProject)
            {
                entry.UsedInShippedProject = true;
            }

            localById[entry.Id] = (entry.Id, entry.Version);
        }

        return localById;
    }

    private static void ReadTargets(
        JsonElement root,
        Dictionary<string, (string Id, string Version)> localById,
        Dictionary<(string Id, string Version), ResolvedNugetPackage> packages,
        Dictionary<(string Id, string Version), HashSet<(string Id, string Version)>> packageDependencies)
    {
        if (!root.TryGetProperty("targets", out JsonElement targetsEl) ||
            targetsEl.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (JsonProperty targetProp in targetsEl.EnumerateObject())
        {
            if (targetProp.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var targetPackagesById = new Dictionary<string, (string Id, string Version)>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty entryProp in targetProp.Value.EnumerateObject())
            {
                if (!entryProp.Value.TryGetProperty("type", out JsonElement typeEl) ||
                    !string.Equals(typeEl.GetString(), "package", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!TrySplitPackageKey(entryProp.Name, out string id, out string version))
                {
                    continue;
                }

                var key = (id, version);
                if (packages.TryGetValue(key, out var canonical))
                {
                    targetPackagesById[canonical.Id] = (canonical.Id, canonical.Version);
                }
                else
                {
                    targetPackagesById[id] = key;
                }
            }

            foreach (JsonProperty entryProp in targetProp.Value.EnumerateObject())
            {
                if (!entryProp.Value.TryGetProperty("type", out JsonElement typeEl) ||
                    !string.Equals(typeEl.GetString(), "package", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!TrySplitPackageKey(entryProp.Name, out string id, out string version) ||
                    !packages.TryGetValue((id, version), out var parentPkg))
                {
                    continue;
                }

                if (!entryProp.Value.TryGetProperty("dependencies", out JsonElement depsEl) ||
                    depsEl.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var parentKey = (parentPkg.Id, parentPkg.Version);
                if (!packageDependencies.TryGetValue(parentKey, out var depSet))
                {
                    depSet = new HashSet<(string Id, string Version)>(PackageKeyComparer);
                    packageDependencies[parentKey] = depSet;
                }

                foreach (JsonProperty depProp in depsEl.EnumerateObject())
                {
                    string depId = depProp.Name;
                    if (targetPackagesById.TryGetValue(depId, out var resolvedDep) &&
                        packages.TryGetValue(resolvedDep, out var canonicalDep))
                    {
                        depSet.Add((canonicalDep.Id, canonicalDep.Version));
                    }
                    else if (localById.TryGetValue(depId, out var fallbackDep) &&
                             packages.TryGetValue(fallbackDep, out var canonicalFallback))
                    {
                        depSet.Add((canonicalFallback.Id, canonicalFallback.Version));
                    }
                }
            }
        }
    }

    private static void ReadDirectDependencies(
        JsonElement root,
        Dictionary<string, (string Id, string Version)> localById,
        HashSet<(string Id, string Version)> directDependencies,
        HashSet<(string Id, string Version)>? nonTestDirectDependencies)
    {
        if (root.TryGetProperty("project", out JsonElement projectEl) &&
            projectEl.ValueKind == JsonValueKind.Object &&
            projectEl.TryGetProperty("frameworks", out JsonElement frameworksEl) &&
            frameworksEl.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty fwProp in frameworksEl.EnumerateObject())
            {
                if (fwProp.Value.ValueKind != JsonValueKind.Object ||
                    !fwProp.Value.TryGetProperty("dependencies", out JsonElement depsEl) ||
                    depsEl.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (JsonProperty depProp in depsEl.EnumerateObject())
                {
                    if (depProp.Value.TryGetProperty("target", out JsonElement targetEl) &&
                        !string.Equals(targetEl.GetString(), "Package", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (localById.TryGetValue(depProp.Name, out var resolved))
                    {
                        directDependencies.Add(resolved);
                        nonTestDirectDependencies?.Add(resolved);
                    }
                }
            }
        }

        if (root.TryGetProperty("projectFileDependencyGroups", out JsonElement groupsEl) &&
            groupsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty groupProp in groupsEl.EnumerateObject())
            {
                if (groupProp.Value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (JsonElement item in groupProp.Value.EnumerateArray())
                {
                    string? raw = item.GetString();
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        continue;
                    }

                    int space = raw.IndexOf(' ');
                    string depId = space > 0 ? raw[..space] : raw;
                    if (localById.TryGetValue(depId, out var resolved))
                    {
                        directDependencies.Add(resolved);
                        nonTestDirectDependencies?.Add(resolved);
                    }
                }
            }
        }
    }

    private static bool TrySplitPackageKey(string key, out string id, out string version)
    {
        int slash = key.IndexOf('/');
        if (slash <= 0 || slash == key.Length - 1)
        {
            id = string.Empty;
            version = string.Empty;
            return false;
        }

        id = key[..slash];
        version = key[(slash + 1)..];
        return true;
    }

    private sealed class NugetPackageKeyComparer : IEqualityComparer<(string Id, string Version)>
    {
        public bool Equals((string Id, string Version) x, (string Id, string Version) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.Id, y.Id) &&
            StringComparer.Ordinal.Equals(x.Version, y.Version);

        public int GetHashCode((string Id, string Version) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Id),
                StringComparer.Ordinal.GetHashCode(obj.Version));
    }
}
