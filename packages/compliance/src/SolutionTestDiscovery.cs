using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Cadence.Compliance;

/// <summary>
/// Declarative execution tier declared via <c>&lt;CadenceTestTier&gt;</c> on runnable xUnit test projects in <c>Cadence.slnx</c>.
/// </summary>
public enum CadenceTestTier
{
    /// <summary>Fast, database-free unit or package-consumer tests executed in <c>dotnet-test-unit</c>.</summary>
    Unit,

    /// <summary>Architecture and governance sentinel tests executed in <c>dotnet-test-unit</c>.</summary>
    Architecture,

    /// <summary>PostgreSQL-backed integration tests executed in <c>dotnet-test-postgres</c>.</summary>
    Integration,

    /// <summary>PostgreSQL-backed end-to-end journey tests executed in <c>dotnet-test-postgres</c>.</summary>
    E2E,
}

/// <summary>Metadata for a runnable .NET test project discovered from <c>Cadence.slnx</c>.</summary>
/// <param name="Name">The project/assembly name (without <c>.dll</c>).</param>
/// <param name="AssemblyFileName">The compiled test assembly file name (e.g., <c>Cadence.UnitTests.dll</c>).</param>
/// <param name="RelativeProjectPath">Repository-relative forward-slash path to the <c>.csproj</c>.</param>
/// <param name="RelativeDirectory">Repository-relative forward-slash directory ending with <c>/</c>.</param>
/// <param name="Tier">The declared (or default <see cref="CadenceTestTier.Unit"/>) execution tier.</param>
public sealed record DiscoveredTestProject(
    string Name,
    string AssemblyFileName,
    string RelativeProjectPath,
    string RelativeDirectory,
    CadenceTestTier Tier)
{
    /// <summary>True when this test project runs in the database-free unit/architecture CI tier.</summary>
    public bool IsUnitGateTier => Tier is CadenceTestTier.Unit or CadenceTestTier.Architecture;

    /// <summary>True when this test project requires PostgreSQL 18 and runs in the database CI tier.</summary>
    public bool IsDatabaseTier => Tier is CadenceTestTier.Integration or CadenceTestTier.E2E;
}

/// <summary>
/// Convention-driven MSBuild discovery for runnable xUnit test projects and non-production support/benchmark projects
/// declared in <c>Cadence.slnx</c>. Shared by <c>Cadence.Cli</c>, <c>Cadence.Compliance</c>, and architecture tests so
/// adding a new per-product test project requires zero manual CI or compliance wiring.
/// </summary>
public static class SolutionTestDiscovery
{
    /// <summary>The canonical XML solution file name at repository root.</summary>
    public const string DefaultSolutionFileName = "Cadence.slnx";

    /// <summary>The MSBuild property declaring a test project's execution tier.</summary>
    public const string TierPropertyName = "CadenceTestTier";

    /// <summary>
    /// Walks upward from <paramref name="startDirectory"/> (or <see cref="AppContext.BaseDirectory"/>) to locate the
    /// directory containing <c>Cadence.slnx</c>, returning <see langword="null"/> if not found.
    /// </summary>
    public static string? TryResolveSolutionRoot(string? startDirectory = null)
    {
        var dir = new DirectoryInfo(startDirectory ?? AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, DefaultSolutionFileName)))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }

    /// <summary>
    /// Discovers every runnable test project declared in <c>Cadence.slnx</c> under <paramref name="repoRoot"/>, ordered
    /// deterministically by <see cref="DiscoveredTestProject.RelativeProjectPath"/>.
    /// </summary>
    public static IReadOnlyList<DiscoveredTestProject> Discover(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        string slnxPath = Path.Combine(repoRoot, DefaultSolutionFileName);
        if (!File.Exists(slnxPath))
        {
            return [];
        }

        var discovered = new List<DiscoveredTestProject>();

        foreach (string relPath in ReadSolutionProjectPaths(slnxPath))
        {
            string fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                continue;
            }

            if (!TryParseTestProject(relPath, fullPath, out var project))
            {
                continue;
            }

            discovered.Add(project!);
        }

        return [.. discovered.OrderBy(p => p.RelativeProjectPath, StringComparer.Ordinal)];
    }

    /// <summary>Discovers all runnable test projects matching any of <paramref name="tiers"/>.</summary>
    public static IReadOnlyList<DiscoveredTestProject> DiscoverByTiers(string repoRoot, params CadenceTestTier[] tiers)
    {
        var tierSet = new HashSet<CadenceTestTier>(tiers);
        return [.. Discover(repoRoot).Where(p => tierSet.Contains(p.Tier))];
    }

    /// <summary>Discovers all unit, architecture, and consumer test projects executed in <c>dotnet-test-unit</c>.</summary>
    public static IReadOnlyList<DiscoveredTestProject> DiscoverUnitGateProjects(string repoRoot) =>
        DiscoverByTiers(repoRoot, CadenceTestTier.Unit, CadenceTestTier.Architecture);

    /// <summary>Discovers all PostgreSQL-backed integration and E2E test projects executed in <c>dotnet-test-postgres</c>.</summary>
    public static IReadOnlyList<DiscoveredTestProject> DiscoverDatabaseProjects(string repoRoot) =>
        DiscoverByTiers(repoRoot, CadenceTestTier.Integration, CadenceTestTier.E2E);

    /// <summary>
    /// Discovers all non-production project assembly names in <c>Cadence.slnx</c>: runnable test projects,
    /// <c>&lt;IsTestProject&gt;false&lt;/IsTestProject&gt;</c> test-support libraries under <c>tests/</c>, and
    /// benchmark projects under <c>benchmarks/</c>.
    /// </summary>
    public static IReadOnlySet<string> DiscoverNonProductionProjectNames(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        string slnxPath = Path.Combine(repoRoot, DefaultSolutionFileName);
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(slnxPath))
        {
            return names;
        }

        foreach (string relPath in ReadSolutionProjectPaths(slnxPath))
        {
            string fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                continue;
            }

            if (TryParseTestProject(relPath, fullPath, out var testProject))
            {
                names.Add(testProject!.Name);
                continue;
            }

            string assemblyName = ReadAssemblyName(fullPath);
            bool isUnderTestsDir = relPath.StartsWith("tests/", StringComparison.OrdinalIgnoreCase)
                || relPath.Contains("/tests/", StringComparison.OrdinalIgnoreCase)
                || relPath.Contains("/consumer-tests/", StringComparison.OrdinalIgnoreCase);
            bool isBenchmark = relPath.Contains("/benchmarks/", StringComparison.OrdinalIgnoreCase)
                || assemblyName.EndsWith(".Benchmarks", StringComparison.Ordinal);

            if (isUnderTestsDir || isBenchmark)
            {
                names.Add(assemblyName);
            }
        }

        return names;
    }

    private static List<string> ReadSolutionProjectPaths(string slnxPath)
    {
        var doc = XDocument.Load(slnxPath);
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var element in doc.Descendants())
        {
            if (!string.Equals(element.Name.LocalName, "Project", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? rawPath = element.Attribute("Path")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(rawPath) ||
                !rawPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string normalized = rawPath.Replace('\\', '/');
            if (seen.Add(normalized))
            {
                paths.Add(normalized);
            }
        }

        return paths;
    }

    private static bool TryParseTestProject(string relativeProjectPath, string fullPath, out DiscoveredTestProject? project)
    {
        project = null;
        XDocument doc;
        try
        {
            doc = XDocument.Load(fullPath);
        }
        catch (XmlException)
        {
            return false;
        }

        string? isTestProjectRaw = ReadProperty(doc, "IsTestProject");
        if (string.Equals(isTestProjectRaw, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool hasTestSdk = doc.Descendants()
            .Where(e => e.Name.LocalName == "PackageReference")
            .Any(e => string.Equals(e.Attribute("Include")?.Value, "Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase));

        bool isExplicitTestProject = string.Equals(isTestProjectRaw, "true", StringComparison.OrdinalIgnoreCase);
        if (!isExplicitTestProject && !hasTestSdk)
        {
            return false;
        }

        string? tierRaw = ReadProperty(doc, TierPropertyName);
        CadenceTestTier tier = ParseTier(tierRaw, relativeProjectPath);

        string name = ReadProperty(doc, "AssemblyName");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = Path.GetFileNameWithoutExtension(relativeProjectPath);
        }

        string dir = Path.GetDirectoryName(relativeProjectPath)?.Replace('\\', '/') ?? "";
        string relDir = dir.Length == 0 ? "" : $"{dir.TrimEnd('/')}/";

        project = new DiscoveredTestProject(
            Name: name,
            AssemblyFileName: $"{name}.dll",
            RelativeProjectPath: relativeProjectPath,
            RelativeDirectory: relDir,
            Tier: tier);
        return true;
    }

    private static CadenceTestTier ParseTier(string? tierRaw, string relativeProjectPath)
    {
        if (string.IsNullOrWhiteSpace(tierRaw))
        {
            return CadenceTestTier.Unit;
        }

        if (Enum.TryParse<CadenceTestTier>(tierRaw.Trim(), ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        throw new InvalidOperationException(
            $"Unsupported <{TierPropertyName}>{tierRaw}</{TierPropertyName}> in '{relativeProjectPath}'. "
            + "Expected Unit, Architecture, Integration, or E2E.");
    }

    private static string ReadAssemblyName(string fullPath)
    {
        try
        {
            var doc = XDocument.Load(fullPath);
            string? assemblyName = ReadProperty(doc, "AssemblyName");
            if (!string.IsNullOrWhiteSpace(assemblyName))
            {
                return assemblyName;
            }
        }
        catch (XmlException)
        {
            // Fall back to project filename below.
        }

        return Path.GetFileNameWithoutExtension(fullPath);
    }

    private static string ReadProperty(XDocument doc, string propertyName) =>
        doc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == propertyName)
            ?.Value.Trim() ?? "";
}
