using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.Cli.Services.Ci;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public partial class LocalCiPlanTests
{
    [Fact]
    public void CiWorkflowParser_ExtractsContainerMatricesAndTriggerGlobsFromCiYml()
    {
        string repoRoot = RepoRoot();
        string[] lines = File.ReadAllLines(Path.Combine(repoRoot, ".github", "workflows", "ci.yml"));
        Func<string, string[]?> resolver = relPath =>
        {
            string fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(fullPath) ? File.ReadAllLines(fullPath) : null;
        };

        var activeTargets = CiWorkflowParser.ParseActiveContainerScanTargets(lines);
        var allTargets = CiWorkflowParser.ParseAllContainerScanTargets(lines, resolver);
        var excludedGlobs = CiWorkflowParser.ParseContainerScanExcludedGlobs(lines, resolver);
        var triggerGlobs = CiWorkflowParser.ParseContainerScanTriggerGlobs(lines, resolver);

        activeTargets.Should().NotBeEmpty();
        allTargets.Should().HaveCountGreaterThanOrEqualTo(activeTargets.Count);
        allTargets.Select(t => t.Target).Should().Contain(activeTargets.Select(t => t.Target));
        excludedGlobs.Should().Contain("packages/cli/**/*.cs");
        triggerGlobs.Should().Contain("docker/Dockerfile.dotnet")
            .And.NotContain("docker/*");
    }

    [Fact]
    public void CiWorkflowParser_ParsesShellRunCommandsWithContinuationsAndBaseRefForwarding()
    {
        const string runScript = """
            # comment line should be ignored
            SCOPE_ARGS=(--base "${{ github.event.pull_request.base.sha }}")
            pnpm cadence check security \
              "${SCOPE_ARGS[@]}" || true
            git diff --exit-code -- docs/openapi/
            echo "not a checked command"
            """;

        var commands = CiWorkflowParser.ParseRunCommands(runScript);
        commands.Should().HaveCount(2);

        commands[0].FileName.Should().Be("pnpm");
        commands[0].Arguments.Should().Equal("cadence", "check", "security");
        commands[0].ForwardsBaseRef.Should().BeTrue();

        commands[1].FileName.Should().Be("git");
        commands[1].Arguments.Should().Equal("diff", "--exit-code", "--", "docs/openapi/");
        commands[1].ForwardsBaseRef.Should().BeFalse();
    }

    [Fact]
    public void CiLocalOverrides_EveryJobAndStepOverrideMatchesCiYmlWithZeroOrphans()
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        var overrides = CiPlan.LoadEmbeddedOverrides();
        var workflowJobs = CiWorkflowParser.ParseWorkflow(lines).ToDictionary(j => j.Key, StringComparer.Ordinal);

        overrides.GitHubOnlyJobs.Keys.Should().BeSubsetOf(workflowJobs.Keys);
        overrides.Jobs.Keys.Should().BeSubsetOf(workflowJobs.Keys);

        var allWorkflowStepKeys = workflowJobs.Values
            .SelectMany(j => j.Steps.Select(s => $"{j.Key}/{s.Name}"))
            .ToHashSet(StringComparer.Ordinal);
        overrides.Steps.Keys.Should().BeSubsetOf(
            allWorkflowStepKeys,
            "every step override in ci-local-overrides.json must correspond to a job/step in .github/workflows/ci.yml");
    }

    [Fact]
    public void CiPlanLoadFromWorkflowLines_FailsClosedOnOrphanJobStepOrUnknownInProcessHandler()
    {
        string[] syntheticWorkflow =
        [
            "jobs:",
            "  lint:",
            "    name: Lint",
            "    steps:",
            "      - name: Run linter",
            "        run: pnpm cadence check markdown",
        ];

        var orphanJobOverrides = new CiLocalOverrides
        {
            GitHubOnlyJobs = new Dictionary<string, string>(StringComparer.Ordinal),
            Jobs = new Dictionary<string, CiJobOverride>(StringComparer.Ordinal)
            {
                ["nonexistent-job"] = new(),
            },
        };
        Action actOrphanJob = () => CiPlan.LoadFromWorkflowLines(syntheticWorkflow, orphanJobOverrides);
        actOrphanJob.Should().Throw<InvalidOperationException>().WithMessage("*nonexistent-job*");

        var orphanStepOverrides = new CiLocalOverrides
        {
            GitHubOnlyJobs = new Dictionary<string, string>(StringComparer.Ordinal),
            Steps = new Dictionary<string, CiStepOverride>(StringComparer.Ordinal)
            {
                ["lint/Missing step"] = new() { CoveredBy = "Other" },
            },
        };
        Action actOrphanStep = () => CiPlan.LoadFromWorkflowLines(syntheticWorkflow, orphanStepOverrides);
        actOrphanStep.Should().Throw<InvalidOperationException>().WithMessage("*Missing step*");

        var unknownHandlerOverrides = new CiLocalOverrides
        {
            GitHubOnlyJobs = new Dictionary<string, string>(StringComparer.Ordinal),
            Steps = new Dictionary<string, CiStepOverride>(StringComparer.Ordinal)
            {
                ["lint/Run linter"] = new()
                {
                    InProcessHandler = "DoesNotExistHandler",
                    InProcessDisplay = "display",
                },
            },
        };
        Action actUnknownHandler = () => CiPlan.LoadFromWorkflowLines(syntheticWorkflow, unknownHandlerOverrides);
        actUnknownHandler.Should().Throw<InvalidOperationException>().WithMessage("*DoesNotExistHandler*");

        var orphanGitHubOnlyOverrides = new CiLocalOverrides
        {
            GitHubOnlyJobs = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ghost-gh-job"] = "does not exist",
            },
            Jobs = new Dictionary<string, CiJobOverride>(StringComparer.Ordinal),
        };
        Action actOrphanGhOnly = () => CiPlan.LoadFromWorkflowLines(syntheticWorkflow, orphanGitHubOnlyOverrides);
        actOrphanGhOnly.Should().Throw<InvalidOperationException>().WithMessage("*ghost-gh-job*");
    }

    [Fact]
    public void CiPlanMergeOverrideShards_FailsClosedOnDuplicateKeysAcrossShards()
    {
        var shardA = new CiLocalOverrides
        {
            Steps = new Dictionary<string, CiStepOverride>(StringComparer.Ordinal)
            {
                ["lint/Run linter"] = new() { RequiredTool = "shellcheck" },
            },
        };
        var shardB = new CiLocalOverrides
        {
            Steps = new Dictionary<string, CiStepOverride>(StringComparer.Ordinal)
            {
                ["lint/Run linter"] = new() { RequiredTool = "hadolint" },
            },
        };

        Action act = () => CiPlan.MergeOverrideShards([("shard-a.json", shardA), ("shard-b.json", shardB)]);
        act.Should().Throw<InvalidOperationException>().WithMessage("*Duplicate Step override 'lint/Run linter'*shard-b.json*");
    }

    [Fact]
    public void Select_WithoutJobs_RunsEveryJobThatIsNotOnRequestOnly()
    {
        CiPlan.Select([]).Select(j => j.Key).Should().Equal(
            "native-aot-build",
            "static-and-lint",
            "repo-quality",
            "dotnet-build",
            "dotnet-quality",
            "docs-build",
            "security",
            "container-security",
            "unit-tests",
            "dotnet-test-unit",
            "dotnet-test-postgres-shard",
            "dotnet-test-postgres",
            "e2e-static-a11y",
            "e2e-live-stack",
            "compliance");
    }

    [Fact]
    public void ParseWorkflow_ExtractsMultilineNeedsForCiGateAndSyntheticWorkflows()
    {
        Workflow.Single(j => j.Key == "ci-gate").Needs.Should().Equal(
            "classify",
            "static-and-lint",
            "repo-quality",
            "dotnet-build",
            "dotnet-quality",
            "native-aot-build",
            "docs-build",
            "security",
            "container-security-preflight",
            "container-security",
            "unit-tests",
            "dotnet-test-unit",
            "dotnet-test-postgres-shard",
            "dotnet-test-postgres",
            "e2e-static-a11y",
            "e2e-live-stack",
            "compliance");

        var parsed = CiWorkflowParser.ParseWorkflow(
        [
            "jobs:",
            "  synthetic-gate:",
            "    name: Synthetic Gate",
            "    needs:",
            "      [",
            "        classify,",
            "        static-and-lint,",
            "        dotnet-quality,",
            "        native-aot-build,",
            "        docs-build,",
            "        security,",
            "        unit-tests,",
            "        dotnet-tests,",
            "        compliance,",
            "      ]",
            "  block-needs:",
            "    needs:",
            "      - static-and-lint",
            "      - security",
        ]);

        parsed[0].Needs.Should().HaveCount(9);
        parsed[1].Needs.Should().Equal("static-and-lint", "security");
    }

    [Fact]
    public void Select_AddsTheJobsANamedJobNeeds_InPlanOrder()
    {
        CiPlan.Select(["container-security"]).Select(j => j.Key).Should().Equal("container-security");
        CiPlan.Select(["compliance"]).Select(j => j.Key).Should().Equal("native-aot-build", "dotnet-build", "docs-build", "unit-tests", "dotnet-test-unit", "dotnet-test-postgres-shard", "dotnet-test-postgres", "e2e-static-a11y", "e2e-live-stack", "compliance");
        CiPlan.Select(["static-and-lint"]).Select(j => j.Key).Should().Equal("native-aot-build", "static-and-lint");
        CiPlan.Select(["repo-quality"]).Select(j => j.Key).Should().Equal("native-aot-build", "repo-quality");
        CiPlan.Select(["docs-build"]).Select(j => j.Key).Should().Equal("native-aot-build", "docs-build");
        CiPlan.Select(["security"]).Select(j => j.Key).Should().Equal("native-aot-build", "security");
        CiPlan.Select(["e2e-static-a11y"]).Select(j => j.Key).Should().Equal("native-aot-build", "docs-build", "e2e-static-a11y");
        CiPlan.Select(["e2e-live-stack", "dotnet-quality"]).Select(j => j.Key).Should().Equal("dotnet-build", "dotnet-quality", "e2e-live-stack");
        CiPlan.Select(["dotnet-test-unit"]).Select(j => j.Key).Should().Equal("dotnet-build", "dotnet-test-unit");
        CiPlan.Select(["dotnet-test-postgres"]).Select(j => j.Key).Should().Equal("dotnet-build", "dotnet-test-postgres-shard", "dotnet-test-postgres");
    }

    [Theory]
    [InlineData("no-such-job", "Unknown job")]
    [InlineData("automerge", "Unknown job")]
    [InlineData("ci-gate", "no local equivalent")]
    [InlineData("classify", "no local equivalent")]
    [InlineData("release-and-archive", "no local equivalent")]
    [InlineData("deploy-docs", "no local equivalent")]
    [InlineData("qualify-release-candidate", "no local equivalent")]
    public void Select_RejectsUnknownAndGitHubOnlyJobs(string key, string message)
    {
        var select = () => CiPlan.Select([key]);

        select.Should().Throw<ArgumentException>().WithMessage($"*{message}*");
    }
}
