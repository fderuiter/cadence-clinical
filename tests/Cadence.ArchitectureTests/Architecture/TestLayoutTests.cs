using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Compliance;

using FluentAssertions;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// Keeps every test tree one folder per project (#4793): each test runs in exactly one project across
/// <c>tests/</c>, <c>products/*/tests/</c>, <c>platform/*/tests/</c>, and <c>packages/*/consumer-tests/</c>, and a
/// test that needs PostgreSQL lives in an <see cref="CadenceTestTier.Integration"/> project, so
/// <c>--filter "Category!=Integration"</c> needs no database.
/// </summary>
public class TestLayoutTests
{
    private static IReadOnlyList<string> DiscoverTestProjectDirectories(string repoRoot)
    {
        var dirs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var project in SolutionTestDiscovery.Discover(repoRoot))
        {
            dirs.Add(project.RelativeDirectory.TrimEnd('/'));
        }

        string testsRoot = Path.Combine(repoRoot, "tests");
        if (Directory.Exists(testsRoot))
        {
            foreach (string childDir in Directory.EnumerateDirectories(testsRoot))
            {
                if (Directory.EnumerateFiles(childDir, "*.csproj").Any())
                {
                    dirs.Add(Path.GetRelativePath(repoRoot, childDir).Replace('\\', '/'));
                }
            }
        }

        return [.. dirs.OrderBy(d => d, StringComparer.Ordinal)];
    }

    [Fact]
    public void EverySourceFile_BelongsToOneTestProjectFolder()
    {
        string root = KernelBoundaryBaseline.RepositoryRoot();
        string tests = Path.Combine(root, "tests");
        var topLevelTestFolders = Directory.EnumerateDirectories(tests)
            .Where(dir => Directory.EnumerateFiles(dir, "*.csproj").Any())
            .Select(Path.GetFileName)
            .ToHashSet(StringComparer.Ordinal);

        var strays = Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(tests, path).Replace('\\', '/'))
            .Where(path => !path.Split('/').Any(segment => segment is "bin" or "obj"))
            .Where(path => !topLevelTestFolders.Contains(path.Split('/')[0]))
            .ToList();

        strays.Should().BeEmpty("every file under tests/ belongs to the project whose folder it is in (docs/TESTING.md)");
    }

    [Fact]
    public void TestProjects_CompileOnlyTheirOwnFolder()
    {
        string root = KernelBoundaryBaseline.RepositoryRoot();
        var projectDirs = DiscoverTestProjectDirectories(root);
        projectDirs.Should().NotBeEmpty("Cadence.slnx must contain test projects");

        foreach (string relDir in projectDirs)
        {
            string fullDir = Path.Combine(root, relDir.Replace('/', Path.DirectorySeparatorChar));
            string[] projects = Directory.GetFiles(fullDir, "*.csproj");
            projects.Should().ContainSingle($"{relDir} holds one project");
            File.ReadAllText(projects[0]).Should().NotContain("<Compile Remove", "a project owns its folder, so it carves nothing out")
                .And.NotContain("<Compile Include", "shared helpers go in Cadence.TestSupport or Cadence.TestSupport.Core, not linked sources");
        }
    }

    [Fact]
    public void IntegrationTraits_OnlyInTheIntegrationProject()
    {
        string root = KernelBoundaryBaseline.RepositoryRoot();
        var integrationDirs = SolutionTestDiscovery.DiscoverByTiers(root, CadenceTestTier.Integration)
            .Select(p => p.RelativeDirectory)
            .ToList();
        var nonIntegrationDirs = DiscoverTestProjectDirectories(root)
            .Select(d => $"{d.TrimEnd('/')}/")
            .Where(dir => !integrationDirs.Contains(dir, StringComparer.OrdinalIgnoreCase))
            .ToList();

        var misplaced = nonIntegrationDirs
            .Select(dir => Path.Combine(root, dir.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar)))
            .Where(Directory.Exists)
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => !path.Split('/').Any(segment => segment is "bin" or "obj"))
            .Where(path => File.ReadAllText(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)))
                .Contains("\"Category\", \"Integration\"", StringComparison.Ordinal))
            .ToList();

        misplaced.Should().BeEmpty("integration projects mark their tests Category=Integration; other projects run without a database");
    }
}
