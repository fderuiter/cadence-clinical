#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Cadence.ToolingCore.Services;

public static partial class LicenseComplianceService
{
    private static int ScanDotNetEcosystem(
        string repoRoot,
        LicensePolicyDocument policy,
        List<LicenseFinding> findings)
    {
        var graph = DotNetRestoreGraphReader.Read(repoRoot);
        if (graph.AssetsFiles.Count == 0)
        {
            if (DotNetRestoreGraphReader.HasAnyDotNetProject(repoRoot))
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

        foreach (var err in graph.Errors)
        {
            // Fail closed: an unreadable restore graph means this project's packages were never checked, so the
            // compliance report must not pass.
            findings.Add(new LicenseFinding(
                "nuget",
                "<assets-unreadable>",
                "0.0.0",
                "<missing>",
                $"Could not read '{err.RelativeAssetsPath}': {err.Message}. Run 'dotnet restore Cadence.slnx' and retry."));
        }

        var projectRefMetadata = CollectNugetPackageReferenceMetadata(repoRoot);

        foreach (var pkg in graph.Packages.Values)
        {
            string? resolvedSpdx = DotNetRestoreGraphReader.ResolveNugetSpdxExpression(
                pkg.RelativePath,
                graph.PackageFolders,
                out string? resolutionError);
            var exemption = FindMatchingExemption(policy, "nuget", pkg.Id, pkg.Version);

            if (exemption is not null)
            {
                ValidateNugetExemptionScope(pkg.Id, pkg.Version, pkg, exemption, projectRefMetadata, findings);
                continue;
            }

            if (string.IsNullOrWhiteSpace(resolvedSpdx))
            {
                findings.Add(new LicenseFinding(
                    "nuget",
                    pkg.Id,
                    pkg.Version,
                    "<missing>",
                    resolutionError ?? "NuGet package .nuspec does not declare a recognizable SPDX license."));
                continue;
            }

            var eval = EvaluateSpdxExpression(resolvedSpdx, policy.Allowlist, policy.Denylist);
            if (!eval.IsAllowed)
            {
                findings.Add(new LicenseFinding("nuget", pkg.Id, pkg.Version, resolvedSpdx, eval.Reason));
            }
        }

        return graph.Packages.Count;
    }

    private sealed record NugetReferenceInfo(string ProjectRelativePath, bool HasPrivateAssetsAll, bool IsTestProject);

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
            bool isTest = DotNetRestoreGraphReader.IsTestProjectAssetsPath(repoRoot, file);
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
        DotNetRestoreGraphReader.ResolvedNugetPackage pkg,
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
