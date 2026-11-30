using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    private const string DatabaseMigratorProjectPath =
        "packages/tooling_core/src/Cadence.DatabaseMigrator/Cadence.DatabaseMigrator.csproj";

    private const string TelemetryProjectPath =
        "packages/telemetry/src/Cadence.Telemetry.csproj";

    private static readonly string[] CsprojContainers = ["apps", "packages", "tests"];

    private static readonly HashSet<string> OpenApiAllPrivateAssetsModules = new(StringComparer.Ordinal)
    {
        "packages/kernel/src/Cadence.Kernel.Modules/Cadence.Kernel.Modules.csproj",
        "apps/execution/module/Cadence.Modules.Execution.csproj",
        "apps/intelligence/src/Cadence.Modules.Intelligence.csproj",
    };

    private static List<string> DiscoverCsprojManifests(RepoSnapshot snapshot, bool hasSolution)
    {
        if (snapshot.Reader is { HasAuthoritativeIndex: true })
        {
            return snapshot.Reader.Paths
                .Where(IsWorkspaceCsprojPath)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();
        }

        var manifests = new List<string>();
        foreach (string container in CsprojContainers)
        {
            string containerDir = Path.Combine(snapshot.RepoRoot, container);
            if (!Directory.Exists(containerDir))
            {
                continue;
            }

            CollectCsprojFiles(snapshot.RepoRoot, containerDir, manifests);
        }

        if (!hasSolution && Directory.Exists(snapshot.RepoRoot))
        {
            foreach (string rootCsproj in Directory.GetFiles(snapshot.RepoRoot, "*.csproj", SearchOption.TopDirectoryOnly))
            {
                manifests.Add(Path.GetRelativePath(snapshot.RepoRoot, rootCsproj).Replace('\\', '/'));
            }
        }

        manifests.Sort(StringComparer.Ordinal);
        return manifests;
    }

    private static void CollectCsprojFiles(string repoRoot, string currentDir, List<string> manifests)
    {
        foreach (string file in Directory.GetFiles(currentDir, "*.csproj", SearchOption.TopDirectoryOnly))
        {
            string rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (IsWorkspaceCsprojPath(rel))
            {
                manifests.Add(rel);
            }
        }

        foreach (string childDir in Directory.GetDirectories(currentDir))
        {
            string name = Path.GetFileName(childDir);
            if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "node_modules", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith('.'))
            {
                continue;
            }

            CollectCsprojFiles(repoRoot, childDir, manifests);
        }
    }

    private static bool IsWorkspaceCsprojPath(string relativePath)
    {
        if (!relativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] parts = relativePath.Split('/');
        if (parts.Length < 2)
        {
            return false;
        }

        if (!string.Equals(parts[0], "apps", StringComparison.Ordinal) &&
            !string.Equals(parts[0], "packages", StringComparison.Ordinal) &&
            !string.Equals(parts[0], "tests", StringComparison.Ordinal))
        {
            return false;
        }

        return !parts.Any(segment =>
            string.Equals(segment, "bin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(segment, "obj", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(segment, "node_modules", StringComparison.OrdinalIgnoreCase));
    }

    private static int ValidateDotNetProjectManifests(
        RepoSnapshot snapshot,
        IReadOnlyList<string> csprojManifests,
        bool hasSolution)
    {
        int errors = 0;
        bool sawMigrator = false;

        foreach (string relativePath in csprojManifests)
        {
            if (string.Equals(relativePath, DatabaseMigratorProjectPath, StringComparison.Ordinal))
            {
                sawMigrator = true;
            }

            errors += ValidateSingleDotNetProjectManifest(snapshot, relativePath);
        }

        if (hasSolution && !sawMigrator && snapshot.Exists(DatabaseMigratorProjectPath))
        {
            errors += ValidateSingleDotNetProjectManifest(snapshot, DatabaseMigratorProjectPath);
        }
        else if (hasSolution && !sawMigrator)
        {
            Console.WriteLine($"[ERROR] Missing EF Core design-time host manifest '{DatabaseMigratorProjectPath}'.");
            errors++;
        }

        return errors;
    }

    private static int ValidateSingleDotNetProjectManifest(RepoSnapshot snapshot, string relativePath)
    {
        if (!TryLoadXmlDocument(snapshot, relativePath, out var doc))
        {
            return 1;
        }

        int errors = 0;
        string sdk = doc.Root!.Attribute("Sdk")?.Value?.Trim() ?? string.Empty;
        bool isWebHost = string.Equals(sdk, "Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase);
        bool isMigrator = string.Equals(relativePath, DatabaseMigratorProjectPath, StringComparison.Ordinal);
        bool isTelemetry = string.Equals(relativePath, TelemetryProjectPath, StringComparison.Ordinal);
        bool isOpenApiAllModule = OpenApiAllPrivateAssetsModules.Contains(relativePath);
        bool migratorHasEfDesign = false;

        foreach (var target in doc.Descendants("Target"))
        {
            if (string.Equals(target.Attribute("Name")?.Value?.Trim(), "RemoveOpenApiSourceGenerator", StringComparison.Ordinal))
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {relativePath} retains retired 'RemoveOpenApiSourceGenerator' target; isolate Microsoft.AspNetCore.OpenApi via PrivateAssets instead (CADDEP005).");
                errors++;
            }
        }

        foreach (var interceptors in doc.Descendants("InterceptorsNamespaces"))
        {
            if (interceptors.Value.Contains("Microsoft.AspNetCore.OpenApi.Generated", StringComparison.Ordinal))
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {relativePath} retains '<InterceptorsNamespaces>' workaround for Microsoft.AspNetCore.OpenApi.Generated; set PrivateAssets=\"analyzers\" on web hosts and Cadence.Telemetry instead (CADDEP005).");
                errors++;
            }
        }

        foreach (var pkgRef in doc.Descendants("PackageReference"))
        {
            string id = pkgRef.Attribute("Include")?.Value?.Trim() ?? string.Empty;
            if (id.Length == 0)
            {
                continue;
            }

            string privateAssets = (pkgRef.Attribute("PrivateAssets")?.Value ?? pkgRef.Element("PrivateAssets")?.Value ?? string.Empty).Trim();
            errors += ValidateProjectPackageReference(
                relativePath,
                id,
                privateAssets,
                isWebHost,
                isMigrator,
                isTelemetry,
                isOpenApiAllModule,
                ref migratorHasEfDesign);
        }

        if (isMigrator && !migratorHasEfDesign)
        {
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {relativePath} must declare <PackageReference Include=\"Microsoft.EntityFrameworkCore.Design\" PrivateAssets=\"all\" /> as the single EF Core design host (CADDEP005).");
            errors++;
        }

        return errors;
    }

    private static int ValidateProjectPackageReference(
        string relativePath,
        string id,
        string privateAssets,
        bool isWebHost,
        bool isMigrator,
        bool isTelemetry,
        bool isOpenApiAllModule,
        ref bool migratorHasEfDesign)
    {
        if (string.Equals(id, "Scalar.AspNetCore", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("Scalar.AspNetCore.", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {relativePath} references retired package '{id}'; remove Scalar.AspNetCore (CADDEP005).");
            return 1;
        }

        if (string.Equals(id, "Microsoft.EntityFrameworkCore.Design", StringComparison.OrdinalIgnoreCase))
        {
            if (!isMigrator)
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {relativePath} references 'Microsoft.EntityFrameworkCore.Design'; isolate EF Core design tooling in '{DatabaseMigratorProjectPath}' (CADDEP005).");
                return 1;
            }

            migratorHasEfDesign = true;
            if (!string.Equals(privateAssets, "all", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {relativePath} must set PrivateAssets=\"all\" on 'Microsoft.EntityFrameworkCore.Design' (CADDEP005).");
                return 1;
            }

            return 0;
        }

        if (!isMigrator &&
            id.StartsWith("Microsoft.CodeAnalysis.", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(id, "Microsoft.CodeAnalysis.NetAnalyzers", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(id, "Microsoft.CodeAnalysis.BannedApiAnalyzers", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {relativePath} references Roslyn compiler/workspace package '{id}' outside '{DatabaseMigratorProjectPath}' (CADDEP005).");
            return 1;
        }

        if (string.Equals(id, "Microsoft.AspNetCore.OpenApi", StringComparison.OrdinalIgnoreCase))
        {
            if (isOpenApiAllModule)
            {
                if (!string.Equals(privateAssets, "all", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine(
                        $"[DEPENDENCY VIOLATION] {relativePath} must set PrivateAssets=\"all\" on 'Microsoft.AspNetCore.OpenApi' (found '{(privateAssets.Length == 0 ? "<none>" : privateAssets)}') (CADDEP005).");
                    return 1;
                }

                return 0;
            }

            if (isWebHost || isTelemetry)
            {
                if (!string.Equals(privateAssets, "analyzers", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine(
                        $"[DEPENDENCY VIOLATION] {relativePath} must set PrivateAssets=\"analyzers\" on 'Microsoft.AspNetCore.OpenApi' so analyzers stay local while runtime OpenAPI DLLs publish (found '{(privateAssets.Length == 0 ? "<none>" : privateAssets)}') (CADDEP005).");
                    return 1;
                }

                return 0;
            }

            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {relativePath} must not reference 'Microsoft.AspNetCore.OpenApi' directly outside web hosts, Cadence.Telemetry, and OpenAPI-mapping modules (CADDEP005).");
            return 1;
        }

        return 0;
    }

    private static bool TryLoadXmlDocument(RepoSnapshot snapshot, string relativePath, out XDocument doc)
    {
        doc = null!;
        if (!snapshot.TryReadText(relativePath, out string xml, out string? readError))
        {
            Console.WriteLine($"[ERROR] Failed to read {relativePath}: {readError}");
            return false;
        }

        try
        {
            doc = XDocument.Parse(xml, LoadOptions.SetLineInfo);
            if (doc.Root is null || !string.Equals(doc.Root.Name.LocalName, "Project", StringComparison.Ordinal))
            {
                Console.WriteLine($"[ERROR] {relativePath} root XML element must be <Project>.");
                return false;
            }

            return true;
        }
        catch (XmlException ex)
        {
            Console.WriteLine($"[ERROR] Failed to parse XML in {relativePath}: {ex.Message}");
            return false;
        }
    }
}
