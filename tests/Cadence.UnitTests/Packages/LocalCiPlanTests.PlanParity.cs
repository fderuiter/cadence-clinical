using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public partial class LocalCiPlanTests
{
    [Fact]
    public void EveryWorkflowJob_IsInThePlanOrListedAsGitHubOnly()
    {
        var planKeys = CiPlan.Jobs.Select(j => j.Key).ToList();

        planKeys.Should().NotIntersectWith(CiPlan.GitHubOnlyJobs.Keys);
        Workflow.Select(j => j.Key).Should().BeEquivalentTo(planKeys.Concat(CiPlan.GitHubOnlyJobs.Keys));
        CiPlan.Jobs.Select(j => j.Name).Should().Equal(planKeys.Select(key => Workflow.Single(w => w.Key == key).Name));
    }

    [Fact]
    public void EachJob_HasTheWorkflowStepsThatRunACommand_InOrder()
    {
        foreach (var job in CiPlan.Jobs)
        {
            var planNames = job.Steps.Select(s => s.Name).ToList();
            var workflowNames = WorkflowJobFor(job).Steps
                .Where(s => s.Run is not null || planNames.Contains(s.Name))
                .Select(s => s.Name);

            planNames.Should().Equal(workflowNames, $"the '{job.Key}' job's steps must match ci.yml");
        }
    }

    [Fact]
    public void EachStep_KeepsGoingAfterAFailureOnlyWhereTheWorkflowStepHasIfAlways()
    {
        foreach (var (job, step, workflowStep) in PlanStepsWithWorkflowSteps())
        {
            bool always = workflowStep.If?.Contains("always()", StringComparison.Ordinal) is true;
            step.Always.Should().Be(always, $"'{job.Key} / {step.Name}' has 'if: {workflowStep.If}' in ci.yml");
        }
    }

    [Fact]
    public void EachLocalCommand_AppearsInItsWorkflowStep()
    {
        FindInvalidInProcessSteps(CiPlan.Jobs).Should().BeEmpty();

        foreach (var (job, step, workflowStep) in PlanStepsWithWorkflowSteps())
        {
            string run = Normalize(workflowStep.Run ?? "");
            foreach (var command in step.Commands)
            {
                run.Should().Contain(Normalize(command.MatchText), $"'{job.Key} / {step.Name}' runs it locally");
            }

            if (step.InProcess is not null)
            {
                step.InProcessCiText.Should().NotBeNull();
                run.Should().Contain(Normalize(step.InProcessCiText!));
            }
            else
            {
                step.InProcessCiText.Should().BeNull($"'{job.Key} / {step.Name}' has null InProcess");
                step.InProcessDisplay.Should().BeNull($"'{job.Key} / {step.Name}' has null InProcess");
                step.InProcessForwardsBaseRef.Should().BeFalse($"'{job.Key} / {step.Name}' has null InProcess");
            }
        }
    }

    /// <summary>
    /// Each checked command (<c>actionlint</c>, <c>hadolint</c>, <c>shellcheck</c>, <c>docker</c>, <c>trivy</c>,
    /// <c>dotnet</c>, <c>pnpm</c>, <c>node</c>, <c>bash</c>, <c>python3</c> and <c>git diff --exit-code</c>) of a
    /// mirrored step is run locally with the same arguments and <c>ForwardsBaseRef</c> semantics. Only shell variables
    /// (<c>$CHANGED_FILES</c>, <c>"$RUNNER_TEMP/..."</c>) may follow, and anything else only where the local command
    /// declares its CI text because it differs on purpose.
    /// </summary>
    [Fact]
    public void EveryDotnetPnpmAndGitDiffCommandInTheWorkflow_IsRunLocallyWithTheSameArguments()
    {
        FindUnmappedWorkflowCommands(CiPlan.Jobs, Workflow).Should().BeEmpty();
        FindForwardsBaseRefMismatches(CiPlan.Jobs, Workflow).Should().BeEmpty();
    }

    [Fact]
    public void EveryUsesActionInMirroredJobs_IsSetupArtifactOrMappedToALocalCommand()
    {
        foreach (var job in CiPlan.Jobs)
        {
            foreach (var workflowStep in WorkflowJobFor(job).Steps.Where(s => s.Uses is not null))
            {
                bool known = SetupAndArtifactActions.Contains(workflowStep.Uses!) || UsesCommands.ContainsKey(workflowStep.Uses!);
                known.Should().BeTrue($"'{job.Key} / {workflowStep.Name}' uses '{workflowStep.Uses}', which must be mapped in LocalCiPlanTests");
            }
        }
    }

    private static List<string> FindInvalidInProcessSteps(IReadOnlyList<CiJob> planJobs)
    {
        var invalid = new List<string>();
        foreach (var job in planJobs)
        {
            foreach (var step in job.Steps)
            {
                if (step.InProcess is not null)
                {
                    if (string.IsNullOrWhiteSpace(step.InProcessCiText))
                    {
                        invalid.Add($"'{job.Key} / {step.Name}' defines InProcess without InProcessCiText");
                    }
                }
                else
                {
                    if (step.InProcessCiText is not null)
                    {
                        invalid.Add($"'{job.Key} / {step.Name}' sets InProcessCiText while InProcess is null");
                    }

                    if (step.InProcessDisplay is not null)
                    {
                        invalid.Add($"'{job.Key} / {step.Name}' sets InProcessDisplay while InProcess is null");
                    }

                    if (step.InProcessForwardsBaseRef)
                    {
                        invalid.Add($"'{job.Key} / {step.Name}' sets InProcessForwardsBaseRef while InProcess is null");
                    }
                }
            }
        }

        return invalid;
    }

    private static List<string> FindUnmappedWorkflowCommands(IReadOnlyList<CiJob> planJobs, IReadOnlyList<WorkflowJob> workflow)
    {
        var unmapped = new List<string>();
        foreach (var job in planJobs)
        {
            var workflowJob = workflow.Single(w => w.Key == job.Key);
            foreach (var step in job.Steps.Where(s => s.NotRunLocally is null))
            {
                var workflowStep = workflowJob.Steps.Single(s => s.Name == step.Name);
                string rawRun = workflowStep.Run ?? "";
                var local = step.Commands.Select(c => (Text: Normalize(c.MatchText), Declared: c.CiText is not null, c.ForwardsBaseRef))
                    .Concat(step.InProcess is null || step.InProcessCiText is null
                        ? []
                        : [(Text: Normalize(step.InProcessCiText), Declared: false, ForwardsBaseRef: step.InProcessForwardsBaseRef)])
                    .ToList();
                var workflowCommands = rawRun.Split('\n')
                    .Select(line => ShellControl().Split(Normalize(line))[0])
                    .Where(IsCheckedWorkflowCommand);

                foreach (var line in workflowCommands.Where(line => !local.Any(l => SameCommand(line, rawRun, l.Text, l.Declared, l.ForwardsBaseRef))))
                {
                    unmapped.Add($"'{job.Key} / {step.Name}' runs '{line}' in ci.yml, so cadence ci must run it with the same arguments and --base forwarding");
                }
            }
        }

        return unmapped;
    }

    private static List<string> FindForwardsBaseRefMismatches(IReadOnlyList<CiJob> planJobs, IReadOnlyList<WorkflowJob> workflow)
    {
        var mismatches = new List<string>();
        foreach (var job in planJobs)
        {
            var workflowJob = workflow.Single(w => w.Key == job.Key);
            foreach (var step in job.Steps.Where(s => s.NotRunLocally is null))
            {
                var workflowStep = workflowJob.Steps.Single(s => s.Name == step.Name);
                string rawRun = workflowStep.Run ?? "";
                var workflowLines = rawRun.Split('\n')
                    .Select(line => ShellControl().Split(Normalize(line))[0])
                    .Where(IsCheckedWorkflowCommand)
                    .ToList();

                foreach (var command in step.Commands)
                {
                    string localText = Normalize(command.MatchText);
                    bool declared = command.CiText is not null;
                    var matchingLines = workflowLines
                        .Where(line => MatchesCommandIgnoringBaseRef(line, localText, declared))
                        .ToList();
                    if (matchingLines.Count == 0)
                    {
                        continue;
                    }

                    bool workflowForwardsBaseRef = matchingLines.Any(line => WorkflowCommandForwardsBaseRef(line, rawRun));
                    if (command.ForwardsBaseRef != workflowForwardsBaseRef)
                    {
                        mismatches.Add(
                            $"'{job.Key} / {step.Name}' command '{command.Display}' sets ForwardsBaseRef={command.ForwardsBaseRef}, " +
                            $"but ci.yml forwards --base={workflowForwardsBaseRef}");
                    }
                }

                if (step.InProcess is not null && step.InProcessCiText is not null)
                {
                    string inProcessText = Normalize(step.InProcessCiText);
                    var matchingLines = workflowLines
                        .Where(line => MatchesCommandIgnoringBaseRef(line, inProcessText, declaredDifference: false))
                        .ToList();
                    if (matchingLines.Count > 0)
                    {
                        bool workflowForwardsBaseRef = matchingLines.Any(line => WorkflowCommandForwardsBaseRef(line, rawRun));
                        if (step.InProcessForwardsBaseRef != workflowForwardsBaseRef)
                        {
                            mismatches.Add(
                                $"'{job.Key} / {step.Name}' InProcess '{inProcessText}' sets InProcessForwardsBaseRef={step.InProcessForwardsBaseRef}, " +
                                $"but ci.yml forwards --base={workflowForwardsBaseRef}");
                        }
                    }
                }
            }
        }

        return mismatches;
    }

    private static bool IsCheckedWorkflowCommand(string line) => CiWorkflowParser.IsCheckedWorkflowCommand(line);

    private static bool SameCommand(string workflowLine, string stepRun, string local, bool declaredDifference, bool localForwardsBaseRef) =>
        MatchesCommandIgnoringBaseRef(workflowLine, local, declaredDifference)
        && WorkflowCommandForwardsBaseRef(workflowLine, stepRun) == localForwardsBaseRef;

    private static bool MatchesCommandIgnoringBaseRef(string workflowLine, string local, bool declaredDifference)
    {
        if (workflowLine == local) return true;
        if (!workflowLine.StartsWith(local + " ", StringComparison.Ordinal)) return false;
        return declaredDifference
            || workflowLine[(local.Length + 1)..].Split(' ').All(token => token.StartsWith('$') || token.StartsWith("\"$", StringComparison.Ordinal));
    }

    private static bool WorkflowCommandForwardsBaseRef(string workflowLine, string stepRun) =>
        CiWorkflowParser.WorkflowCommandForwardsBaseRef(workflowLine, stepRun);

    [Fact]
    public void StepsAreLeftOutLocally_OnlyWhenTheWorkflowRunsThemOnPushAlone()
    {
        foreach (var (job, step, workflowStep) in PlanStepsWithWorkflowSteps().Where(t => t.Step.NotRunLocally is not null))
        {
            step.NotRunLocally.Should().NotBeNullOrWhiteSpace();
            bool pushOnly = RulesetService.RequiresPushEvent(WorkflowJobFor(job).If ?? "")
                || RulesetService.RequiresPushEvent(workflowStep.If ?? "");
            bool runnerProvisioning = (workflowStep.Run ?? "").Contains("steps.playwright-cache.outputs.cache-hit", StringComparison.Ordinal)
                || (workflowStep.Run ?? "").Contains("corepack enable --install-directory", StringComparison.Ordinal)
                || (workflowStep.Run ?? "").Contains("node scripts/run-cli.js doctor --auto-fix --linters-only", StringComparison.Ordinal);
            bool githubSarifUpload = workflowStep.Uses == "github/codeql-action/upload-sarif";
            bool pullRequestOnly = string.Equals(workflowStep.If?.Trim(), "github.event_name == 'pull_request'", StringComparison.Ordinal);
            (pushOnly || runnerProvisioning || githubSarifUpload || pullRequestOnly).Should().BeTrue($"'{job.Key} / {step.Name}' is never run locally");
        }

        foreach (var job in CiPlan.Jobs)
        {
            bool pushOnly = WorkflowJobFor(job).If is { } jobIf && RulesetService.RequiresPushEvent(jobIf);
            (job.OnRequestOnly is not null).Should().Be(pushOnly, $"'{job.Key}' runs by default unless CI runs it on push alone");
        }
    }

    [Fact]
    public void JobNeeds_MatchTheWorkflow()
    {
        foreach (var job in CiPlan.Jobs)
        {
            job.Needs.Should().Equal(WorkflowJobFor(job).Needs, $"'{job.Key}' needs the same jobs as in ci.yml");
            job.NeedsStep.Keys.Should().BeSubsetOf(job.Needs);
            foreach (var stepKey in job.NeedsStep.Values)
            {
                CiPlan.Jobs.SelectMany(j => j.Steps).Should().Contain(s => s.Key == stepKey);
            }
        }
    }

    [Fact]
    public void CoveredBy_NamesAStepThatRunsEarlier()
    {
        FindCoveredByViolations(CiPlan.Jobs, RootPackageScripts).Should().BeEmpty();
    }

    [Theory]
    [InlineData("node scripts/run-cli.js check unknown-gate")]
    [InlineData("bash scripts/unmapped-gate.sh")]
    [InlineData("python3 scripts/unmapped-check.py")]
    [InlineData("hadolint --failure-threshold warning \"${DOCKERFILES[@]}\"")]
    [InlineData("shellcheck --severity=warning \"${SHELL_SCRIPTS[@]}\"")]
    [InlineData("docker build -t cadence-extra:latest .")]
    [InlineData("trivy fs .")]
    public void FindUnmappedWorkflowCommands_RejectsUnmappedNodeBashPython3HadolintShellCheckDockerAndTrivyCommands(string driftedCommand)
    {
        var parsed = CiWorkflowParser.ParseWorkflow(
        [
            "jobs:",
            "  sample:",
            "    name: Sample",
            "    steps:",
            "      - name: Run actionlint",
            "        run: node scripts/run-cli.js check actionlint",
            "      - name: Check",
            $"        run: {driftedCommand}",
        ]);
        var plan = new[]
        {
            new CiJob("sample", "Sample",
            [
                new CiStep("sample", "Run actionlint") { Commands = [new CiCommand("node", ["scripts/run-cli.js", "check", "actionlint"])] },
                new CiStep("sample", "Check") { Commands = [new CiCommand("dotnet", ["build", "Cadence.slnx"])] },
            ]),
        };

        FindUnmappedWorkflowCommands(plan, parsed).Should().ContainSingle()
            .Which.Should().Contain("sample / Check").And.Contain(driftedCommand);
    }

    [Fact]
    public void NullInProcessWithCiTextOrDisplay_IsRejectedByInProcessAndCommandParityChecks()
    {
        var parsed = CiWorkflowParser.ParseWorkflow(
        [
            "jobs:",
            "  dotnet-tests:",
            "    name: Tests",
            "    steps:",
            "      - name: Verify DB",
            "        run: |",
            "          bash scripts/test-check-database-test-results.sh",
            "          bash scripts/check-database-test-results.sh",
        ]);
        var plan = new[]
        {
            new CiJob("dotnet-tests", "Tests",
            [
                new CiStep("dotnet-tests", "Verify DB")
                {
                    Commands = [new CiCommand("bash", ["scripts/test-check-database-test-results.sh"])],
                    InProcessDisplay = "verify DB",
                    InProcessCiText = "bash scripts/check-database-test-results.sh",
                },
            ]),
        };

        FindInvalidInProcessSteps(plan).Should().Equal(
            "'dotnet-tests / Verify DB' sets InProcessCiText while InProcess is null",
            "'dotnet-tests / Verify DB' sets InProcessDisplay while InProcess is null");
        FindUnmappedWorkflowCommands(plan, parsed).Should().ContainSingle()
            .Which.Should().Contain("bash scripts/check-database-test-results.sh");
    }

    [Fact]
    public void FindForwardsBaseRefMismatches_RejectsMissingOrUnexpectedBaseRefForwarding()
    {
        var parsed = CiWorkflowParser.ParseWorkflow(
        [
            "jobs:",
            "  quality:",
            "    name: Quality",
            "    steps:",
            "      - name: Scoped sentinels",
            "        run: |",
            "          SCOPE_ARGS=(--base \"origin/$BASE_REF\")",
            "          node scripts/run-cli.js check deid \"${SCOPE_ARGS[@]}\"",
            "      - name: Full markdown",
            "        run: node scripts/run-cli.js check markdown",
            "      - name: Snapshot guard",
            "        run: |",
            "          SCOPE_ARGS=(--base \"origin/$BASE_REF\")",
            "          node scripts/run-cli.js check gxp-snapshot \"${SCOPE_ARGS[@]}\"",
        ]);
        var driftedPlan = new[]
        {
            new CiJob("quality", "Quality",
            [
                new CiStep("quality", "Scoped sentinels")
                {
                    Commands = [new CiCommand("node", ["scripts/run-cli.js", "check", "deid"], ForwardsBaseRef: false)],
                },
                new CiStep("quality", "Full markdown")
                {
                    Commands = [new CiCommand("node", ["scripts/run-cli.js", "check", "markdown"], ForwardsBaseRef: true)],
                },
                new CiStep("quality", "Snapshot guard")
                {
                    InProcess = (_, _) => 0,
                    InProcessDisplay = "check snapshot",
                    InProcessCiText = "node scripts/run-cli.js check gxp-snapshot",
                    InProcessForwardsBaseRef = false,
                },
            ]),
        };

        FindForwardsBaseRefMismatches(driftedPlan, parsed).Should().HaveCount(3);
        FindUnmappedWorkflowCommands(driftedPlan, parsed).Should().HaveCount(3);
    }

    [Fact]
    public void FindCoveredByViolations_RejectsExcludedGatesAliasesUncoveredCommandsAndOutOfOrderSteps()
    {
        var driftedPlan = new[]
        {
            new CiJob("dotnet-quality", "Quality",
            [
                new CiStep("dotnet-quality", "Run Cadence quality sentinels")
                {
                    Commands =
                    [
                        new CiCommand("dotnet", ["run", "--no-build", "--project", "packages/cli/src/Cadence.Cli.csproj", "--", "check", "--exclude", "vulnerabilities", "--exclude", "audit-security"], ForwardsBaseRef: true),
                    ],
                },
            ]),
            new CiJob("security", "Security",
            [
                new CiStep("security", "Excluded gate")
                {
                    CoveredBy = "dotnet-quality/Run Cadence quality sentinels",
                    Commands = [new CiCommand("node", ["scripts/run-cli.js", "check", "vulnerabilities"])],
                },
                new CiStep("security", "Excluded via alias")
                {
                    CoveredBy = "dotnet-quality/Run Cadence quality sentinels",
                    Commands = [new CiCommand("node", ["scripts/run-cli.js", "check", "security"])],
                },
                new CiStep("security", "Wrong command")
                {
                    CoveredBy = "dotnet-quality/Run Cadence quality sentinels",
                    Commands = [new CiCommand("pnpm", ["install", "--frozen-lockfile"])],
                },
                new CiStep("security", "Later target")
                {
                    CoveredBy = "security/Final step",
                    Commands = [new CiCommand("pnpm", ["lint"])],
                },
                new CiStep("security", "Final step")
                {
                    Commands = [new CiCommand("pnpm", ["lint"])],
                },
            ]),
        };

        var violations = FindCoveredByViolations(driftedPlan, RootPackageScripts);
        violations.Should().HaveCount(4);
        violations.Should().Contain(v => v.Contains("excludes gate 'vulnerabilities'", StringComparison.Ordinal));
        violations.Should().Contain(v => v.Contains("excludes gate 'security'", StringComparison.Ordinal));
        violations.Should().Contain(v => v.Contains("pnpm install --frozen-lockfile", StringComparison.Ordinal));
        violations.Should().Contain(v => v.Contains("does not run earlier", StringComparison.Ordinal));
    }
}
