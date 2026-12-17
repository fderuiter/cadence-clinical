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
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));

        var activeTargets = CiWorkflowParser.ParseActiveContainerScanTargets(lines);
        var allTargets = CiWorkflowParser.ParseAllContainerScanTargets(lines);
        var excludedGlobs = CiWorkflowParser.ParseContainerScanExcludedGlobs(lines);
        var triggerGlobs = CiWorkflowParser.ParseContainerScanTriggerGlobs(lines);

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
}
