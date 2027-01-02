using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using Cadence.Cli.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public partial class LocalCiPlanTests
{
    private static readonly JsonSerializerOptions EquivalenceJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [Fact]
    public void DerivedCiPlanAndShardedQualityGates_MatchCanonicalPreRefactorBaselineSnapshot()
    {
        string baselineDir = Path.Combine(
            RepoRoot(),
            "tests",
            "Cadence.UnitTests",
            "Packages",
            "Fixtures",
            "ci-baseline");
        Directory.Exists(baselineDir).Should().BeTrue("the domain-sharded CI baseline directory must exist");

        JsonObject expectedNode = LoadShardedBaselineRollup(baselineDir);

        string aotRid = CiPlan.AotRuntimeIdentifier;
        var current = new
        {
            GitHubOnlyJobs = CiPlan.GitHubOnlyJobs.OrderBy(k => k.Key, StringComparer.Ordinal)
                .ToDictionary(k => k.Key, v => v.Value, StringComparer.Ordinal),
            ActiveContainerScanTargets = CiPlan.ActiveContainerScanTargets.Select(t => new
            {
                t.Target,
                t.Context,
                t.Dockerfile,
                t.AppName,
                t.ImageTag,
            }).ToList(),
            ContainerScanTargets = CiPlan.ContainerScanTargets.Select(t => new
            {
                t.Target,
                t.Context,
                t.Dockerfile,
                t.AppName,
                t.ImageTag,
            }).ToList(),
            ContainerScanExcludedGlobs = CiPlan.ContainerScanExcludedGlobs.ToList(),
            ContainerScanTriggerGlobs = CiPlan.ContainerScanTriggerGlobs.ToList(),
            Jobs = CiPlan.Jobs.Select(j => new
            {
                j.Key,
                j.Name,
                Needs = j.Needs.ToList(),
                NeedsStep = j.NeedsStep.OrderBy(k => k.Key, StringComparer.Ordinal)
                    .ToDictionary(k => k.Key, v => v.Value, StringComparer.Ordinal),
                j.OnRequestOnly,
                Steps = j.Steps.Select(s => new
                {
                    s.Job,
                    s.Name,
                    s.Always,
                    s.CoveredBy,
                    s.RequiredTool,
                    s.ToolHint,
                    s.NotRunLocally,
                    s.NeedsDocker,
                    s.NeedsPostgres,
                    s.ScopedDatabaseTest,
                    Files = s.Files.ToString(),
                    s.NoFilesMessage,
                    CleanDirectories = s.CleanDirectories.ToList(),
                    Environment = s.Environment.OrderBy(k => k.Key, StringComparer.Ordinal)
                        .ToDictionary(k => k.Key, v => v.Value, StringComparer.Ordinal),
                    EnvironmentIfPassed = s.EnvironmentIfPassed.Select(e => new
                    {
                        StepKey = e.StepKey,
                        Name = e.Name,
                        e.Value,
                    }).ToList(),
                    RestoreFiles = s.RestoreFiles.ToList(),
                    HasInProcess = s.InProcess is not null,
                    s.InProcessDisplay,
                    s.InProcessCiText,
                    s.InProcessForwardsBaseRef,
                    Commands = s.Commands.Select(c => new
                    {
                        c.FileName,
                        Arguments = c.Arguments.Select(a => a == aotRid ? "{AOT_RID}" : a).ToList(),
                        c.CiText,
                        AllowedExitCodes = c.AllowedExitCodes?.ToList(),
                        c.ForwardsBaseRef,
                    }).ToList(),
                }).ToList(),
            }).ToList(),
            QualityGates = QualityGates.All.Select((g, i) => new
            {
                Index = i,
                g.Name,
                Aliases = g.Aliases.ToList(),
                g.Checks,
                PreCommit = g.PreCommit.ToString(),
                g.PreCommitNote,
                g.TakesFiles,
                g.PostBuild,
                g.PostBuildSkipNote,
            }).ToList(),
        };

        string actualJson = JsonSerializer.Serialize(current, EquivalenceJsonOptions);
        JsonNode? actualNode = JsonNode.Parse(actualJson);
        JsonNode.DeepEquals(actualNode, expectedNode).Should().BeTrue(
            "workflow-derived CiPlan and sharded QualityGates.All must preserve 100% behavioral equivalence with the sharded baseline");

        string actualCanonicalSha = ComputeCanonicalSha256(actualNode!);
        string expectedCanonicalSha = ComputeCanonicalSha256(expectedNode);
        actualCanonicalSha.Should().Be(
            expectedCanonicalSha,
            "the canonical SHA-256 digest of the live CiPlan + QualityGates projection must match the rolled-up sharded baseline byte-for-byte");
    }

    private static JsonObject LoadShardedBaselineRollup(string baselineDir)
    {
        var expectedRootFiles = new[] { "container-scan.json", "github-only-jobs.json" };
        var actualRootFiles = Directory.EnumerateFiles(baselineDir, "*.json", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        actualRootFiles.Should().Equal(
            expectedRootFiles,
            "ci-baseline/ root must contain exactly github-only-jobs.json and container-scan.json with zero orphans");

        var expectedSubdirs = new[] { "jobs", "quality-gates" };
        var actualSubdirs = Directory.EnumerateDirectories(baselineDir, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        actualSubdirs.Should().Equal(
            expectedSubdirs,
            "ci-baseline/ must contain exactly jobs/ and quality-gates/ shard directories");

        JsonNode githubOnlyJobs = ParseShard(Path.Combine(baselineDir, "github-only-jobs.json"));
        JsonObject containerScan = ParseShard(Path.Combine(baselineDir, "container-scan.json")).AsObject();

        JsonArray jobs = LoadIndexedObjectShards(Path.Combine(baselineDir, "jobs"), "jobs");
        JsonArray qualityGates = LoadIndexedArrayShards(Path.Combine(baselineDir, "quality-gates"), "quality-gates");

        return new JsonObject
        {
            ["GitHubOnlyJobs"] = githubOnlyJobs.DeepClone(),
            ["ActiveContainerScanTargets"] = containerScan["ActiveContainerScanTargets"]!.DeepClone(),
            ["ContainerScanTargets"] = containerScan["ContainerScanTargets"]!.DeepClone(),
            ["ContainerScanExcludedGlobs"] = containerScan["ContainerScanExcludedGlobs"]!.DeepClone(),
            ["ContainerScanTriggerGlobs"] = containerScan["ContainerScanTriggerGlobs"]!.DeepClone(),
            ["Jobs"] = jobs,
            ["QualityGates"] = qualityGates,
        };
    }

    private static JsonArray LoadIndexedObjectShards(string shardDir, string label)
    {
        List<string> keys = ReadAndVerifyShardIndex(shardDir, label);
        var result = new JsonArray();
        foreach (string key in keys)
        {
            JsonNode shard = ParseShard(Path.Combine(shardDir, $"{key}.json"));
            result.Add(shard.DeepClone());
        }

        return result;
    }

    private static JsonArray LoadIndexedArrayShards(string shardDir, string label)
    {
        List<string> keys = ReadAndVerifyShardIndex(shardDir, label);
        var result = new JsonArray();
        foreach (string key in keys)
        {
            JsonArray shard = ParseShard(Path.Combine(shardDir, $"{key}.json")).AsArray();
            foreach (JsonNode? item in shard)
            {
                result.Add(item?.DeepClone());
            }
        }

        return result;
    }

    private static List<string> ReadAndVerifyShardIndex(string shardDir, string label)
    {
        string indexPath = Path.Combine(shardDir, "index.json");
        File.Exists(indexPath).Should().BeTrue($"ci-baseline/{label}/index.json must exist");

        List<string> keys = ParseShard(indexPath)
            .AsArray()
            .Select(n => n!.GetValue<string>())
            .ToList();
        keys.Should().NotBeEmpty($"ci-baseline/{label}/index.json must list at least one shard");
        keys.Should().OnlyHaveUniqueItems($"ci-baseline/{label}/index.json must not contain duplicate keys");

        var expectedFiles = keys.Select(k => $"{k}.json")
            .Append("index.json")
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        var actualFiles = Directory.EnumerateFiles(shardDir, "*.json", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        actualFiles.Should().Equal(
            expectedFiles,
            $"ci-baseline/{label}/ must have zero orphan or missing shard files relative to index.json");

        return keys;
    }

    private static JsonNode ParseShard(string path)
    {
        File.Exists(path).Should().BeTrue($"shard file '{path}' must exist");
        return JsonNode.Parse(File.ReadAllText(path))
            ?? throw new InvalidOperationException($"Shard file '{path}' parsed to null.");
    }

    private static string ComputeCanonicalSha256(JsonNode node)
    {
        string canonical = node.ToJsonString(EquivalenceJsonOptions).ReplaceLineEndings("\n") + "\n";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(hash);
    }
}
