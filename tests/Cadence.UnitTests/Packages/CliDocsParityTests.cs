using System;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public class CliDocsParityTests
{
    private const string ProgramSource = """
        AddCommand(root, "doctor", "Validates system dependencies", DoctorCommand.Configure);
        AddCommand(root, "detect-duplication", "Finds duplicated code", () => DuplicationDetectorService.DetectDuplication());
        var db = AddBranch(root, "db", "Database management");
        AddCommand(db, "reset", "Resets the datastores", DbCommands.Reset);

        private static void AddCommand(Command parent, string name, string description, Func<int> execute) =>
            AddCommand(parent, name, description, command => command.SetAction(_ => execute()));
        """;

    [Fact]
    public void FindUndocumentedCommands_WhenEveryCommandIsDocumented_ReturnsEmpty()
    {
        const string docs = """
            ### `cadence doctor`
            | `detect-duplication` | Finds duplicated code |
            ### `cadence db`
            #### `cadence db reset`
            """;

        CliDocsGeneratorService.FindUndocumentedCommands(ProgramSource, docs).Should().BeEmpty();
    }

    [Fact]
    public void FindUndocumentedCommands_WhenCommandsAreMissing_ReturnsTheirNames()
    {
        const string docs = """
            ### `cadence doctor`
            The doctor command resets nothing and detects duplication nowhere.
            """;

        CliDocsGeneratorService.FindUndocumentedCommands(ProgramSource, docs)
            .Should().BeEquivalentTo("detect-duplication", "db", "reset");
    }

    [Fact]
    public void GateDocsCheck_OnCurrentRepository_ReturnsTrue()
    {
        GateDocs.Check(FindRepoRoot()).Should().BeTrue();
    }

    [Fact]
    public void GateDocsCheck_WhenSynthesizedRegionIsMutatedOrMissingMarkers_FailsClosed()
    {
        string realRoot = FindRepoRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"gate-docs-parity-{Guid.NewGuid():N}");
        try
        {
            var allPaths = GateDocs.AllRegions.Select(r => r.RelativePath)
                .Concat(GateDocs.BuildTimeRegions.Select(r => r.RelativePath))
                .Distinct(StringComparer.Ordinal);
            foreach (string relPath in allPaths)
            {
                string dest = Path.Combine(tempRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Path.Combine(realRoot, relPath.Replace('/', Path.DirectorySeparatorChar)), dest, overwrite: true);
            }

            // Copy/symlink inputs read by CodeMetadataCatalog and CI synthesis during region rendering.
            CopyTree(Path.Combine(realRoot, "docs", "schema"), Path.Combine(tempRoot, "docs", "schema"));
            Directory.CreateSymbolicLink(Path.Combine(tempRoot, ".github"), Path.Combine(realRoot, ".github"));
            Directory.CreateSymbolicLink(Path.Combine(tempRoot, "apps"), Path.Combine(realRoot, "apps"));
            Directory.CreateSymbolicLink(Path.Combine(tempRoot, "packages"), Path.Combine(realRoot, "packages"));
            Directory.CreateSymbolicLink(Path.Combine(tempRoot, "platform"), Path.Combine(realRoot, "platform"));
            Directory.CreateSymbolicLink(Path.Combine(tempRoot, "products"), Path.Combine(realRoot, "products"));

            GateDocs.Check(tempRoot).Should().BeTrue();

            // Mutating a committed region fails closed.
            string localDevDoc = Path.Combine(tempRoot, "docs", "LOCAL_DEV_ENVIRONMENT.md");
            string originalLocalDev = File.ReadAllText(localDevDoc);
            File.WriteAllText(localDevDoc, originalLocalDev.Replace("8018", "8019", StringComparison.Ordinal));
            GateDocs.Check(tempRoot).Should().BeFalse();
            File.WriteAllText(localDevDoc, originalLocalDev);
            GateDocs.Check(tempRoot).Should().BeTrue();

            // Removing a build-time marker in docs/cli.md fails closed.
            string cliDoc = Path.Combine(tempRoot, "docs", "cli.md");
            string originalCli = File.ReadAllText(cliDoc);
            File.WriteAllText(cliDoc, originalCli.Replace("<!-- check-ports:end -->", "", StringComparison.Ordinal));
            GateDocs.Check(tempRoot).Should().BeFalse();
            File.WriteAllText(cliDoc, originalCli);

            // Removing any build-time marker in docs/CI.md fails closed.
            string ciDoc = Path.Combine(tempRoot, "docs", "CI.md");
            string originalCi = File.ReadAllText(ciDoc);
            foreach (string marker in new[] { "<!-- quality-gates:end -->", "<!-- ci-workflows:end -->", "<!-- ci-jobs:end -->" })
            {
                File.WriteAllText(ciDoc, originalCi.Replace(marker, "", StringComparison.Ordinal));
                GateDocs.Check(tempRoot).Should().BeFalse($"removing {marker} must fail closed");
                File.WriteAllText(ciDoc, originalCi);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void GateDocsWriteBuildTime_EmitsCliAndCiFragmentsContainingAllGatesAndDefaultPorts()
    {
        string realRoot = FindRepoRoot();
        string tempOut = Path.Combine(Path.GetTempPath(), $"gate-docs-buildtime-{Guid.NewGuid():N}");
        try
        {
            GateDocs.WriteBuildTime(realRoot, tempOut).Should().Be(0);

            string cliGates = File.ReadAllText(Path.Combine(tempOut, "cli-quality-gates.md"));
            string cliPorts = File.ReadAllText(Path.Combine(tempOut, "cli-check-ports.md"));
            string ciGates = File.ReadAllText(Path.Combine(tempOut, "ci-quality-gates.md"));
            string ciWorkflows = File.ReadAllText(Path.Combine(tempOut, "ci-workflows.md"));
            string ciJobs = File.ReadAllText(Path.Combine(tempOut, "ci-jobs.md"));

            foreach (var gate in QualityGates.All)
            {
                cliGates.Should().Contain($"`{gate.Name}`");
                ciGates.Should().Contain($"`{gate.Name}`");
            }

            ciGates.Should().Contain($"runs these {QualityGates.All.Count} gates");
            cliPorts.Should().Contain(PortCheckerService.FormatPortRanges(PortCheckerService.DefaultPorts));
            ciWorkflows.Should().Contain("`ci.yml`");
            ciWorkflows.Should().Contain("`conflict-check.yml`");
            ciJobs.Should().Contain("`static-and-lint`");
            ciJobs.Should().Contain("`ci-gate`");
            ciJobs.Should().Contain("`classify`");
        }
        finally
        {
            if (Directory.Exists(tempOut))
            {
                Directory.Delete(tempOut, recursive: true);
            }
        }
    }

    private static void CopyTree(string srcDir, string dstDir)
    {
        Directory.CreateDirectory(dstDir);
        foreach (string file in Directory.EnumerateFiles(srcDir, "*", SearchOption.TopDirectoryOnly))
        {
            File.Copy(file, Path.Combine(dstDir, Path.GetFileName(file)), overwrite: true);
        }
    }

    private static string FindRepoRoot()
    {
        string current = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(Path.Combine(current, "Cadence.slnx")))
            {
                return current;
            }

            current = Directory.GetParent(current)?.FullName ?? string.Empty;
        }

        throw new InvalidOperationException("Cadence.slnx not found.");
    }
}
