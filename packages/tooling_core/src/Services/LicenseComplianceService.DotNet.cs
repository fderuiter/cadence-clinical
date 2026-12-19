#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace Cadence.ToolingCore.Services;

public static partial class LicenseComplianceService
{
    private static readonly Dictionary<string, string> KnownLegacyLicenseUrls = new(StringComparer.OrdinalIgnoreCase)
    {
        ["http://opensource.org/licenses/mit-license.php"] = "MIT",
        ["https://opensource.org/licenses/mit-license.php"] = "MIT",
        ["https://opensource.org/licenses/MIT"] = "MIT",
        ["https://github.com/dotnet/corefx/blob/master/LICENSE.TXT"] = "MIT",
        ["https://github.com/dotnet/runtime/blob/main/LICENSE.TXT"] = "MIT",
        ["http://www.apache.org/licenses/LICENSE-2.0"] = "Apache-2.0",
        ["https://www.apache.org/licenses/LICENSE-2.0"] = "Apache-2.0",
    };

    /// <summary>
    /// SPDX <c>LicenseRef</c> reported for an embedded license file that reads as commercial, proprietary or copyleft. It
    /// is on no allowlist, so the package fails unless the policy ledger grants it a scoped exemption.
    /// </summary>
    private const string CommercialOrCopyleftLicenseFileId = "LicenseRef-Commercial-Or-Copyleft-License-File";

    /// <summary>Phrases that mark an embedded license file as commercial, proprietary or copyleft.</summary>
    private static readonly string[] RestrictiveLicenseFileMarkers =
    [
        "commercial license",
        "commercial use license",
        "proprietary license",
        "proprietary software",
        "non-commercial",
        "noncommercial",
        "GNU AFFERO GENERAL PUBLIC LICENSE",
        "GNU GENERAL PUBLIC LICENSE",
        "Server Side Public License",
        "Business Source License",
    ];

    private static int ScanDotNetEcosystem(
        string repoRoot,
        LicensePolicyDocument policy,
        List<LicenseFinding> findings)
    {
        var assetsFiles = FindProjectAssetsFiles(repoRoot);
        if (assetsFiles.Count == 0)
        {
            if (HasAnyDotNetProject(repoRoot))
            {
                findings.Add(new LicenseFinding(
                    "nuget",
                    "<restore-missing>",
                    "0.0.0",
                    "<missing>",
                    "No obj/project.assets.json files found. Run 'dotnet restore Cadence.slnx' before running license compliance."));
            }

            return 0;
        }

        var packages = new Dictionary<(string Id, string Version), ResolvedNugetPackage>();
        var packageFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string assetsPath in assetsFiles)
        {
            bool isTestProject = IsTestProjectAssetsPath(repoRoot, assetsPath);
            CollectNugetPackagesFromAssets(repoRoot, assetsPath, isTestProject, packages, packageFolders, findings);
        }

        var projectRefMetadata = CollectNugetPackageReferenceMetadata(repoRoot);

        foreach (var ((id, version), pkg) in packages)
        {
            string? resolvedSpdx = ResolveNugetSpdxExpression(pkg.RelativePath, packageFolders, out string? resolutionError);
            var exemption = FindMatchingExemption(policy, "nuget", id, version);

            if (exemption is not null)
            {
                ValidateNugetExemptionScope(id, version, pkg, exemption, projectRefMetadata, findings);
                continue;
            }

            if (string.IsNullOrWhiteSpace(resolvedSpdx))
            {
                findings.Add(new LicenseFinding(
                    "nuget",
                    id,
                    version,
                    "<missing>",
                    resolutionError ?? "NuGet package .nuspec does not declare a recognizable SPDX license."));
                continue;
            }

            var eval = EvaluateSpdxExpression(resolvedSpdx, policy.Allowlist, policy.Denylist);
            if (!eval.IsAllowed)
            {
                findings.Add(new LicenseFinding("nuget", id, version, resolvedSpdx, eval.Reason));
            }
        }

        return packages.Count;
    }

    private sealed class ResolvedNugetPackage(string relativePath)
    {
        public string RelativePath { get; } = relativePath;
        public bool UsedInNonTestProject { get; set; }
    }

    private sealed record NugetReferenceInfo(string ProjectRelativePath, bool HasPrivateAssetsAll, bool IsTestProject);

    private static List<string> FindProjectAssetsFiles(string repoRoot)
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

    private static bool HasAnyDotNetProject(string repoRoot)
    {
        if (File.Exists(Path.Combine(repoRoot, "Cadence.slnx")) ||
            File.Exists(Path.Combine(repoRoot, "Directory.Packages.props")))
        {
            return true;
        }

        return Directory.EnumerateFiles(repoRoot, "*.csproj", SearchOption.AllDirectories)
            .Any(p => !p.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsTestProjectAssetsPath(string repoRoot, string assetsPath)
    {
        string rel = Path.GetRelativePath(repoRoot, assetsPath).Replace('\\', '/');
        return rel.StartsWith("tests/", StringComparison.OrdinalIgnoreCase) ||
               rel.Contains("/tests/", StringComparison.OrdinalIgnoreCase) ||
               rel.Contains("/consumer-tests/", StringComparison.OrdinalIgnoreCase) ||
               rel.Contains("/benchmarks/", StringComparison.OrdinalIgnoreCase) ||
               rel.Contains(".Tests/", StringComparison.OrdinalIgnoreCase) ||
               rel.Contains("UnitTests/", StringComparison.OrdinalIgnoreCase) ||
               rel.Contains("IntegrationTests/", StringComparison.OrdinalIgnoreCase) ||
               rel.Contains("ArchitectureTests/", StringComparison.OrdinalIgnoreCase) ||
               rel.Contains("E2ETests/", StringComparison.OrdinalIgnoreCase);
    }

    private static void CollectNugetPackagesFromAssets(
        string repoRoot,
        string assetsPath,
        bool isTestProject,
        Dictionary<(string Id, string Version), ResolvedNugetPackage> packages,
        HashSet<string> packageFolders,
        List<LicenseFinding> findings)
    {
        try
        {
            using var stream = File.OpenRead(assetsPath);
            using var doc = JsonDocument.Parse(stream);
            JsonElement root = doc.RootElement;

            if (root.TryGetProperty("packageFolders", out JsonElement foldersEl) &&
                foldersEl.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty folderProp in foldersEl.EnumerateObject())
                {
                    if (!string.IsNullOrWhiteSpace(folderProp.Name))
                    {
                        packageFolders.Add(folderProp.Name);
                    }
                }
            }

            if (!root.TryGetProperty("libraries", out JsonElement libsEl) ||
                libsEl.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (JsonProperty libProp in libsEl.EnumerateObject())
            {
                if (!libProp.Value.TryGetProperty("type", out JsonElement typeEl) ||
                    !string.Equals(typeEl.GetString(), "package", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int slash = libProp.Name.IndexOf('/');
                if (slash <= 0 || slash == libProp.Name.Length - 1)
                {
                    continue;
                }

                string id = libProp.Name[..slash];
                string version = libProp.Name[(slash + 1)..];
                string relPath = libProp.Value.TryGetProperty("path", out JsonElement pathEl) &&
                                 !string.IsNullOrWhiteSpace(pathEl.GetString())
                    ? pathEl.GetString()!
                    : $"{id.ToLowerInvariant()}/{version.ToLowerInvariant()}";

                var key = (id, version);
                if (!packages.TryGetValue(key, out var entry))
                {
                    entry = new ResolvedNugetPackage(relPath);
                    packages[key] = entry;
                }

                if (!isTestProject)
                {
                    entry.UsedInNonTestProject = true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Fail closed: an unreadable restore graph means this project's packages were never checked, so the
            // compliance report must not pass.
            string relativeAssetsPath = Path.GetRelativePath(repoRoot, assetsPath).Replace('\\', '/');
            findings.Add(new LicenseFinding(
                "nuget",
                "<assets-unreadable>",
                "0.0.0",
                "<missing>",
                $"Could not read '{relativeAssetsPath}': {ex.Message}. Run 'dotnet restore Cadence.slnx' and retry."));
        }
    }

    private static string? ResolveNugetSpdxExpression(
        string packageRelativePath,
        HashSet<string> packageFolders,
        out string? error)
    {
        error = null;
        string normalizedRel = packageRelativePath.Replace('/', Path.DirectorySeparatorChar);

        foreach (string folder in packageFolders)
        {
            string pkgDir = Path.Combine(folder, normalizedRel);
            if (!Directory.Exists(pkgDir))
            {
                continue;
            }

            string? nuspecPath = Directory.EnumerateFiles(pkgDir, "*.nuspec", SearchOption.TopDirectoryOnly).FirstOrDefault();
            if (nuspecPath is null)
            {
                error = $"Package directory '{pkgDir}' is missing a .nuspec file.";
                return null;
            }

            return ParseNuspecLicense(nuspecPath, pkgDir, out error);
        }

        error = $"NuGet package '{packageRelativePath}' was not found in local NuGet package folders.";
        return null;
    }

    private static string? ParseNuspecLicense(string nuspecPath, string pkgDir, out string? error)
    {
        error = null;
        try
        {
            var doc = XDocument.Load(nuspecPath);
            var metadata = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "metadata");
            if (metadata is null)
            {
                error = $"Missing <metadata> element in '{Path.GetFileName(nuspecPath)}'.";
                return null;
            }

            var licenseEl = metadata.Elements().FirstOrDefault(e => e.Name.LocalName == "license");
            if (licenseEl is not null)
            {
                string typeAttr = licenseEl.Attribute("type")?.Value?.Trim() ?? string.Empty;
                string value = licenseEl.Value.Trim();

                if (string.Equals(typeAttr, "expression", StringComparison.OrdinalIgnoreCase))
                {
                    return value;
                }

                if (string.Equals(typeAttr, "file", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(value))
                {
                    return ClassifyEmbeddedLicenseFile(pkgDir, value, out error);
                }
            }

            var licenseUrlEl = metadata.Elements().FirstOrDefault(e => e.Name.LocalName == "licenseUrl");
            if (licenseUrlEl is not null)
            {
                string url = licenseUrlEl.Value.Trim();
                if (KnownLegacyLicenseUrls.TryGetValue(url, out string? mappedSpdx))
                {
                    return mappedSpdx;
                }

                error = $"Unrecognized legacy <licenseUrl> '{url}' without an SPDX <license type=\"expression\">.";
                return null;
            }

            error = $"No <license> or recognized <licenseUrl> declared in '{Path.GetFileName(nuspecPath)}'.";
            return null;
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException)
        {
            error = $"Failed to parse '{Path.GetFileName(nuspecPath)}': {ex.Message}";
            return null;
        }
    }

    private static string? ClassifyEmbeddedLicenseFile(string pkgDir, string relativeFile, out string? error)
    {
        error = null;
        string fullPath = Path.Combine(pkgDir, relativeFile.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fullPath))
        {
            error = $"Embedded license file '{relativeFile}' not found in NuGet package.";
            return null;
        }

        string text = File.ReadAllText(fullPath);
        if (text.Contains("SONAR Source-Available License", StringComparison.OrdinalIgnoreCase))
        {
            return "LicenseRef-Sonar-Source-Available-1.0"; // deid-ignore: SPDX LicenseRef identifier, not PHI
        }

        if (text.Contains("GNU LESSER GENERAL PUBLIC LICENSE", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Version 3", StringComparison.OrdinalIgnoreCase))
        {
            return "LGPL-3.0-only";
        }

        if (text.Contains("SQLite is Public Domain", StringComparison.OrdinalIgnoreCase))
        {
            return "Unlicense";
        }

        // A commercial, proprietary or copyleft license often carries MIT or Apache third-party notices; classify it before
        // the permissive markers so those notices cannot make the whole file read as permissive.
        if (Array.Exists(RestrictiveLicenseFileMarkers, marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase)))
        {
            return CommercialOrCopyleftLicenseFileId;
        }

        if (text.Contains("Apache License", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Version 2.0", StringComparison.OrdinalIgnoreCase))
        {
            return "Apache-2.0";
        }

        if (text.Contains("Permission is hereby granted, free of charge", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("THE SOFTWARE IS PROVIDED \"AS IS\"", StringComparison.OrdinalIgnoreCase))
        {
            return "MIT";
        }

        if (text.Contains("Redistribution and use in source and binary forms", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Neither the name of", StringComparison.OrdinalIgnoreCase))
        {
            return "BSD-3-Clause";
        }

        if (text.Contains("Redistribution and use in source and binary forms", StringComparison.OrdinalIgnoreCase))
        {
            return "BSD-2-Clause";
        }

        error = $"Embedded license file '{relativeFile}' could not be classified as a recognized SPDX license.";
        return null;
    }

    private static Dictionary<string, List<NugetReferenceInfo>> CollectNugetPackageReferenceMetadata(string repoRoot)
    {
        var map = new Dictionary<string, List<NugetReferenceInfo>>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();

        foreach (string rootProp in new[] { "Directory.Build.props", "Directory.Build.targets" })
        {
            string p = Path.Combine(repoRoot, rootProp);
            if (File.Exists(p))
            {
                files.Add(p);
            }
        }

        foreach (string csproj in Directory.EnumerateFiles(repoRoot, "*.csproj", SearchOption.AllDirectories))
        {
            if (csproj.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                csproj.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                csproj.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            files.Add(csproj);
        }

        foreach (string file in files)
        {
            string rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            bool isTest = IsTestProjectAssetsPath(repoRoot, file);
            try
            {
                var doc = XDocument.Load(file);
                foreach (var pkgRef in doc.Descendants().Where(e => e.Name.LocalName == "PackageReference"))
                {
                    string? include = pkgRef.Attribute("Include")?.Value?.Trim();
                    if (string.IsNullOrWhiteSpace(include))
                    {
                        continue;
                    }

                    string? privateAssetsAttr = pkgRef.Attribute("PrivateAssets")?.Value?.Trim();
                    string? privateAssetsEl = pkgRef.Elements().FirstOrDefault(e => e.Name.LocalName == "PrivateAssets")?.Value.Trim();
                    bool hasPrivateAssetsAll =
                        string.Equals(privateAssetsAttr, "all", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(privateAssetsEl, "all", StringComparison.OrdinalIgnoreCase);

                    if (!map.TryGetValue(include, out var list))
                    {
                        list = [];
                        map[include] = list;
                    }

                    list.Add(new NugetReferenceInfo(rel, hasPrivateAssetsAll, isTest));
                }
            }
            catch (Exception ex) when (ex is IOException or System.Xml.XmlException)
            {
                // Ignored here; XML validity is enforced by DependencyValidatorService.
            }
        }

        return map;
    }

    private static void ValidateNugetExemptionScope(
        string id,
        string version,
        ResolvedNugetPackage pkg,
        LicenseExemptionRecord exemption,
        Dictionary<string, List<NugetReferenceInfo>> refMetadata,
        List<LicenseFinding> findings)
    {
        if (string.Equals(exemption.Scope, "build-time-only", StringComparison.OrdinalIgnoreCase))
        {
            if (!refMetadata.TryGetValue(id, out var refs) || refs.Count == 0)
            {
                findings.Add(new LicenseFinding(
                    "nuget",
                    id,
                    version,
                    exemption.SpdxExpression,
                    "Exemption scope 'build-time-only' requires an explicit <PackageReference> with PrivateAssets=\"all\"; package is transitive or unverified."));
                return;
            }

            var nonPrivate = refs.Where(r => !r.HasPrivateAssetsAll).ToList();
            if (nonPrivate.Count > 0)
            {
                string offenders = string.Join(", ", nonPrivate.Select(r => r.ProjectRelativePath));
                findings.Add(new LicenseFinding(
                    "nuget",
                    id,
                    version,
                    exemption.SpdxExpression,
                    $"Exemption scope 'build-time-only' violated: PackageReference in [{offenders}] is missing PrivateAssets=\"all\"."));
            }

            return;
        }

        if (string.Equals(exemption.Scope, "test-only", StringComparison.OrdinalIgnoreCase) && pkg.UsedInNonTestProject)
        {
            findings.Add(new LicenseFinding(
                "nuget",
                id,
                version,
                exemption.SpdxExpression,
                "Exemption scope 'test-only' violated: package is resolved by a non-test project."));
        }
    }
}
