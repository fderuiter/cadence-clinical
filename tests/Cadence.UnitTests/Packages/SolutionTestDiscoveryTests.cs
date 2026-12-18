using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using Cadence.Compliance;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Verifies parity between the C# <see cref="SolutionTestDiscovery"/> helper and the Bash
/// <c>scripts/discover-dotnet-test-projects.sh</c> helper, and enforces product test isolation invariants.
/// </summary>
public sealed class SolutionTestDiscoveryTests
{
    [Theory]
    [InlineData("unit")]
    [InlineData("postgres")]
    [InlineData("all")]
    public void CSharpAndBashDiscovery_ReturnIdenticalSortedProjectLists(string mode)
    {
        string root = LocateRepoRoot();
        IReadOnlyList<string> csharp = mode switch
        {
            "unit" => SolutionTestDiscovery.DiscoverUnitGateProjects(root).Select(p => p.RelativeProjectPath).ToList(),
            "postgres" => SolutionTestDiscovery.DiscoverDatabaseProjects(root).Select(p => p.RelativeProjectPath).ToList(),
            _ => SolutionTestDiscovery.Discover(root).Select(p => p.RelativeProjectPath).ToList(),
        };

        IReadOnlyList<string> bash = RunBashDiscovery(root, mode);

        csharp.Should().NotBeEmpty();
        bash.Should().Equal(csharp, $"scripts/discover-dotnet-test-projects.sh {mode} must match SolutionTestDiscovery");
    }

    [Fact]
    public void PilotProductTestProjects_AreDiscoveredInCorrectTiers_AndHaveZeroLegacyAppOrSiblingProductRefs()
    {
        string root = LocateRepoRoot();
        var unitAssemblies = SolutionTestDiscovery.DiscoverUnitGateProjects(root).Select(p => p.Name).ToList();
        var dbAssemblies = SolutionTestDiscovery.DiscoverDatabaseProjects(root).Select(p => p.Name).ToList();

        unitAssemblies.Should().Contain("Cadence.Products.Beacon.UnitTests");
        unitAssemblies.Should().Contain("Cadence.Products.Atlas.UnitTests");
        dbAssemblies.Should().Contain("Cadence.Products.Beacon.IntegrationTests");
        dbAssemblies.Should().Contain("Cadence.Products.Atlas.IntegrationTests");

        // Every product-scoped test project under products/*/tests/ must not reference apps/* or sibling products/*.
        var productTestProjects = SolutionTestDiscovery.Discover(root)
            .Where(p => p.RelativeProjectPath.StartsWith("products/", StringComparison.Ordinal))
            .ToList();

        productTestProjects.Should().NotBeEmpty();
        foreach (var project in productTestProjects)
        {
            string[] segments = project.RelativeProjectPath.Split('/');
            string ownerProduct = segments[1];
            string fullPath = Path.Combine(root, project.RelativeProjectPath);
            string projectDir = Path.GetDirectoryName(fullPath)!;
            var doc = XDocument.Load(fullPath);

            foreach (var pr in doc.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
            {
                string include = pr.Attribute("Include")?.Value ?? "";
                string resolved = Path.GetFullPath(Path.Combine(projectDir, include.Replace('\\', Path.DirectorySeparatorChar)));
                string relRef = Path.GetRelativePath(root, resolved).Replace('\\', '/');

                relRef.Should().NotStartWith("apps/",
                    $"{project.RelativeProjectPath} must not reference legacy apps/* ({relRef})");

                if (relRef.StartsWith("products/", StringComparison.Ordinal))
                {
                    string refProduct = relRef.Split('/')[1];
                    refProduct.Should().Be(ownerProduct,
                        $"{project.RelativeProjectPath} must not reference sibling product '{refProduct}' ({relRef})");
                }
            }
        }
    }

    [Theory]
    [InlineData("tests/Cadence.TestSupport.Core/Cadence.TestSupport.Core.csproj")]
    [InlineData("tests/Cadence.TestSupport.Xunit/Cadence.TestSupport.Xunit.csproj")]
    [InlineData("tests/Cadence.TestSupport.Kernel/Cadence.TestSupport.Kernel.csproj")]
    public void LeanTestSupportLibraries_HaveZeroAppsOrProductsReferences_AndAreNotDiscoveredAsRunnableTests(string relativeProjectPath)
    {
        string root = LocateRepoRoot();
        string fullPath = Path.Combine(root, relativeProjectPath.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(fullPath).Should().BeTrue();

        SolutionTestDiscovery.Discover(root)
            .Select(p => p.RelativeProjectPath)
            .Should().NotContain(relativeProjectPath, $"{relativeProjectPath} is a support library, not a runnable test project");

        string projectDir = Path.GetDirectoryName(fullPath)!;
        var doc = XDocument.Load(fullPath);
        foreach (var pr in doc.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
        {
            string include = pr.Attribute("Include")?.Value ?? "";
            string resolved = Path.GetFullPath(Path.Combine(projectDir, include.Replace('\\', Path.DirectorySeparatorChar)));
            string relRef = Path.GetRelativePath(root, resolved).Replace('\\', '/');

            relRef.Should().NotStartWith("apps/", $"{relativeProjectPath} must not reference apps/* ({relRef})");
            relRef.Should().NotStartWith("products/", $"{relativeProjectPath} must not reference products/* ({relRef})");
        }
    }

    private static IReadOnlyList<string> RunBashDiscovery(string repoRoot, string mode)
    {
        var psi = new ProcessStartInfo("bash")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("scripts/discover-dotnet-test-projects.sh");
        psi.ArgumentList.Add(mode);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start bash.");
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, $"discover-dotnet-test-projects.sh failed: {stderr}");

        return stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string LocateRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Cadence.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Cadence.slnx above AppContext.BaseDirectory.");
    }
}
