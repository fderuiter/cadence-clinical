using System;
using System.IO;
using System.Linq;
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
        string baselinePath = Path.Combine(
            RepoRoot(),
            "tests",
            "Cadence.UnitTests",
            "Packages",
            "Fixtures",
            "ci-plan-and-gates-baseline.json");
        File.Exists(baselinePath).Should().BeTrue("the canonical pre-refactor baseline snapshot fixture must exist");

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
        string expectedJson = File.ReadAllText(baselinePath);

        JsonNode? actualNode = JsonNode.Parse(actualJson);
        JsonNode? expectedNode = JsonNode.Parse(expectedJson);
        JsonNode.DeepEquals(actualNode, expectedNode).Should().BeTrue(
            "workflow-derived CiPlan and sharded QualityGates.All must preserve 100% behavioral equivalence with the pre-refactor baseline");
    }
}
