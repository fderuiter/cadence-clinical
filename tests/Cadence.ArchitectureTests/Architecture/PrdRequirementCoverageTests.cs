using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Compliance;

using FluentAssertions;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// Enforces a shrink-only ratchet baseline over canonical <c>PRD-*</c> requirements that do not yet have an automated
/// backend or frontend test tag across <see cref="RtmGeneratorService.TestSearchDirs"/>, sharded per <c>PRD-&lt;PREFIX&gt;</c>
/// under <see cref="BaselineDirectory"/>, and rejects unknown or misapplied requirement tags across C#, Vitest, and
/// Playwright suites.
/// </summary>
public sealed class PrdRequirementCoverageTests
{
    public const string BaselineDirectory = "tests/Cadence.ArchitectureTests/ArchitectureBaselines/prd-requirement-coverage";

    public const string LegacyMonolithicBaselinePath = "tests/Cadence.ArchitectureTests/ArchitectureBaselines/prd-requirement-coverage.baseline.txt";

    private const string ShardExtension = ".baseline.txt";

    private static readonly object Gate = new();

    private static readonly string[] HeaderLines =
    [
        "# Canonical PRD-* requirements with no automated backend or frontend test tag yet.",
        "# One requirement ID per line, sorted ordinally. Shards may only shrink and empty shards are deleted:",
        "# tag a test that proves a listed requirement ([GxPRequirement('PRD-...')] or @req:PRD-...) and run",
        "# CADENCE_UPDATE_BASELINE=1 dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj --filter FullyQualifiedName~PrdRequirementCoverageTests.",
    ];

    internal static string ExtractPrefix(string requirementId)
    {
        ArgumentNullException.ThrowIfNull(requirementId);
        if (!requirementId.StartsWith("PRD-", StringComparison.Ordinal))
        {
            throw new FormatException($"Expected 'PRD-<PREFIX>-<N>' requirement ID, got '{requirementId}'.");
        }

        int secondDash = requirementId.IndexOf('-', 4);
        if (secondDash <= 4 || secondDash == requirementId.Length - 1)
        {
            throw new FormatException($"Expected 'PRD-<PREFIX>-<N>' requirement ID, got '{requirementId}'.");
        }

        return requirementId[4..secondDash];
    }

    internal static IReadOnlyList<string> ReadShards(string baselineDirectory)
    {
        if (!Directory.Exists(baselineDirectory))
        {
            return [];
        }

        return Directory.EnumerateFiles(baselineDirectory, "*" + ShardExtension, SearchOption.TopDirectoryOnly)
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .SelectMany(ReadShardLines)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    internal static void WriteShards(IEnumerable<string> requirementIds, string baselineDirectory)
    {
        var grouped = requirementIds
            .Distinct(StringComparer.Ordinal)
            .GroupBy(ExtractPrefix, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Order(StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);

        if (Directory.Exists(baselineDirectory))
        {
            foreach (string existingShard in Directory.GetFiles(baselineDirectory, "*" + ShardExtension, SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(existingShard);
                string prefix = fileName[..^ShardExtension.Length];
                if (!grouped.TryGetValue(prefix, out var shardEntries) || shardEntries.Count == 0)
                {
                    File.Delete(existingShard);
                }
            }
        }

        foreach (var (prefix, shardEntries) in grouped.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (shardEntries.Count == 0)
            {
                continue;
            }

            Directory.CreateDirectory(baselineDirectory);
            File.WriteAllText(
                Path.Combine(baselineDirectory, prefix + ShardExtension),
                string.Join("\n", HeaderLines.Concat(shardEntries)) + "\n");
        }
    }

    [Fact(DisplayName = "EveryCanonicalPrdRequirement_HasATaggedTest_OrIsInTheShrinkOnlyBaseline")]
    [Trait("Category", "Architecture")]
    public void EveryCanonicalPrdRequirementHasATaggedTestOrIsInTheShrinkOnlyBaseline()
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();
        File.Exists(Path.Combine(repoRoot, LegacyMonolithicBaselinePath))
            .Should().BeFalse("monolithic prd-requirement-coverage.baseline.txt must not exist once sharded by PRD-<PREFIX>");

        var requirements = RtmGeneratorService.LoadRequirements(repoRoot);
        var scan = RequirementTagScanner.ScanDirectoriesWithViolations(repoRoot, RtmGeneratorService.TestSearchDirs);

        scan.Violations.Should().BeEmpty(
            "misapplied file-level, suite-level, class-level, or restricted requirement tags must never fabricate coverage");

        var knownIds = requirements.Keys.ToHashSet(StringComparer.Ordinal);
        var unknownTags = scan.Tests
            .SelectMany(t => t.RequirementIds.Where(id => !knownIds.Contains(id)).Select(id => $"{t.File}:{t.Line} ({id})"))
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();
        unknownTags.Should().BeEmpty("every backend and frontend requirement tag must reference a defined requirement ID");

        var coveredIds = scan.Tests
            .SelectMany(t => t.RequirementIds)
            .ToHashSet(StringComparer.Ordinal);

        var unmappedPrdIds = requirements.Values
            .Where(r => !r.IsLegacyAlias && r.Id.StartsWith("PRD-", StringComparison.Ordinal) && !coveredIds.Contains(r.Id))
            .Select(r => r.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

        string shardDir = Path.Combine(repoRoot, BaselineDirectory);
        var comparison = VerifyShards(unmappedPrdIds, shardDir);
        comparison.IsClean.Should().BeTrue(
            comparison.Describe(
                "PrdRequirementCoverage",
                nameof(PrdRequirementCoverageTests),
                "Tag a test whose assertions prove the new PRD-* requirement using [GxPRequirement] or @req:PRD-... (see docs/TESTING.md)."));

        Directory.Exists(shardDir).Should().BeTrue();
        var shardFiles = Directory.GetFiles(shardDir, "*" + ShardExtension, SearchOption.TopDirectoryOnly);
        shardFiles.Should().NotBeEmpty();
        foreach (string shardFile in shardFiles)
        {
            string expectedPrefix = Path.GetFileName(shardFile)[..^ShardExtension.Length];
            var lines = ReadShardLines(shardFile);
            lines.Should().NotBeEmpty("empty PRD prefix shards must be deleted automatically");
            lines.Should().BeInAscendingOrder(StringComparer.Ordinal).And.OnlyHaveUniqueItems();
            lines.Should().OnlyContain(
                id => ExtractPrefix(id) == expectedPrefix,
                "every PRD requirement ID must live in its owning PRD-<PREFIX> shard");
        }
    }

    [Fact(DisplayName = "ShrinkOnlyPrdBaseline_RejectsNewUncoveredRequirements_AndFlagsNewlyCoveredStaleEntries")]
    [Trait("Category", "Architecture")]
    public void ShrinkOnlyPrdBaselineRejectsNewUncoveredRequirementsAndFlagsNewlyCoveredStaleEntries()
    {
        IReadOnlyList<string> baseline = ["PRD-DEMO-002", "PRD-DEMO-003"];
        IReadOnlyList<string> actual = ["PRD-DEMO-003", "PRD-DEMO-004"];

        var comparison = ShrinkOnlyBaseline.Compare(BaselineDirectory + "/", actual, baseline);
        comparison.IsClean.Should().BeFalse();
        comparison.NewViolations.Should().Equal("PRD-DEMO-004");
        comparison.StaleEntries.Should().Equal("PRD-DEMO-002");
    }

    [Fact(DisplayName = "PrdRequirementCoverage_UpdateMode_DeletesCoveredPrefixShards_AndNeverAddsUncoveredRequirements")]
    [Trait("Category", "Architecture")]
    public void PrdRequirementCoverageUpdateModeDeletesCoveredPrefixShardsAndNeverAddsUncoveredRequirements()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"prd-coverage-shards-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            WriteShards(["PRD-CTMS-001", "PRD-CTMS-002", "PRD-DEMO-001"], tempDir);
            string demoShard = Path.Combine(tempDir, "DEMO.baseline.txt");
            string ctmsShard = Path.Combine(tempDir, "CTMS.baseline.txt");
            File.Exists(demoShard).Should().BeTrue();

            var comparison = VerifyShards(
                actual: ["PRD-CTMS-002", "PRD-NEW-001"],
                baselineDirectory: tempDir,
                updateOverride: true);

            File.Exists(demoShard).Should().BeFalse("DEMO shard reached zero entries and must be deleted");
            File.Exists(ctmsShard).Should().BeTrue();
            ReadShards(tempDir).Should().Equal("PRD-CTMS-002");
            comparison.StaleEntries.Should().BeEmpty();
            comparison.NewViolations.Should().Equal("PRD-NEW-001");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static ShrinkOnlyBaseline.Comparison VerifyShards(
        IReadOnlyList<string> actual,
        string baselineDirectory,
        bool? updateOverride = null)
    {
        bool shouldUpdate = updateOverride ?? KernelBoundaryBaseline.UpdateRequested;
        if (!shouldUpdate)
        {
            return ShrinkOnlyBaseline.Compare(BaselineDirectory + "/", actual, ReadShards(baselineDirectory));
        }

        lock (Gate)
        {
            var comparison = ShrinkOnlyBaseline.Compare(BaselineDirectory + "/", actual, ReadShards(baselineDirectory));
            if (Directory.Exists(baselineDirectory))
            {
                var staleByPrefix = comparison.StaleEntries
                    .GroupBy(ExtractPrefix, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

                foreach (string shardPath in Directory.GetFiles(baselineDirectory, "*" + ShardExtension, SearchOption.TopDirectoryOnly))
                {
                    string fileName = Path.GetFileName(shardPath);
                    string prefix = fileName[..^ShardExtension.Length];
                    var existing = ReadShardLines(shardPath);
                    if (existing.Count == 0)
                    {
                        File.Delete(shardPath);
                        continue;
                    }

                    if (!staleByPrefix.TryGetValue(prefix, out var staleSet) || staleSet.Count == 0)
                    {
                        continue;
                    }

                    var kept = existing
                        .Except(staleSet, StringComparer.Ordinal)
                        .Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal)
                        .ToList();

                    if (kept.Count == 0)
                    {
                        File.Delete(shardPath);
                    }
                    else if (!existing.SequenceEqual(kept, StringComparer.Ordinal))
                    {
                        File.WriteAllText(shardPath, string.Join("\n", HeaderLines.Concat(kept)) + "\n");
                    }
                }
            }

            return ShrinkOnlyBaseline.Compare(BaselineDirectory + "/", actual, ReadShards(baselineDirectory));
        }
    }

    private static List<string> ReadShardLines(string shardPath) =>
        File.ReadAllLines(shardPath)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToList();
}
