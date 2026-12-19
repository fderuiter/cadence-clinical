using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Primitives;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Keeps <see cref="CiPlan"/> (<c>cadence ci</c>, #5017) in step with <c>.github/workflows/ci.yml</c>: a job or step
/// added, renamed, removed, or given a different command in the workflow fails here until the plan follows.
/// </summary>
public partial class LocalCiPlanTests
{
    private static readonly IReadOnlyDictionary<string, string> UsesCommands = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Container build and Trivy scan actions map directly to local CLI commands.
        ["docker/build-push-action"] = "docker build",
        ["./.github/actions/docker-buildx-cached"] = "docker build",
        ["aquasecurity/trivy-action"] = "trivy image",
    };

    private static readonly HashSet<string> SetupAndArtifactActions = new(StringComparer.Ordinal)
    {
        "actions/checkout",
        "actions/setup-dotnet",
        "actions/setup-node",
        "./.github/actions/setup-node-pnpm",
        "./.github/actions/setup-dotnet",
        "./.github/actions/fetch-cadence-cli",
        "./.github/actions/dotnet-build-artifact",
        "./.github/actions/download-postgres-shard-evidence",
        "./.github/actions/download-verified-artifact",
        // pnpm is activated via Corepack per ADR-2508 rather than pnpm/action-setup.
        "actions/cache",
        "actions/upload-artifact",
        "actions/download-artifact",
        "docker/setup-buildx-action",
        "github/codeql-action/upload-sarif",
    };

    private static readonly IReadOnlyDictionary<string, string> RootPackageScripts = LoadRootPackageScripts();

    private static readonly IReadOnlyList<WorkflowJob> Workflow = CiWorkflowParser.ParseWorkflow(
        File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml")));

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

    private static List<string> FindCoveredByViolations(
        IReadOnlyList<CiJob> planJobs,
        IReadOnlyDictionary<string, string> packageScripts)
    {
        var violations = new List<string>();
        var stepsInOrder = planJobs.SelectMany(j => j.Steps.Select(s => (Job: j, Step: s))).ToList();
        var indexByKey = stepsInOrder
            .Select((entry, idx) => (entry.Step.Key, Index: idx))
            .ToDictionary(x => x.Key, x => x.Index, StringComparer.Ordinal);

        for (int idx = 0; idx < stepsInOrder.Count; idx++)
        {
            var (job, step) = stepsInOrder[idx];
            if (step.CoveredBy is null)
            {
                continue;
            }

            if (!indexByKey.TryGetValue(step.CoveredBy, out int coverIdx))
            {
                violations.Add($"'{step.Key}' sets CoveredBy='{step.CoveredBy}', which does not exist in CiPlan.Jobs");
                continue;
            }

            if (coverIdx >= idx)
            {
                violations.Add($"'{step.Key}' sets CoveredBy='{step.CoveredBy}', which does not run earlier");
                continue;
            }

            var (coverJob, coverStep) = stepsInOrder[coverIdx];
            if (coverStep.NotRunLocally is not null)
            {
                violations.Add($"'{step.Key}' cannot be covered by '{coverStep.Key}' because '{coverStep.Key}' has NotRunLocally");
                continue;
            }

            if ((coverJob.OnRequestOnly is not null || coverJob.Key == CiPlan.ContainerSecurityJobKey) && coverJob.Key != job.Key)
            {
                violations.Add($"'{step.Key}' cannot be covered by conditional or on-request job '{coverJob.Key}'");
                continue;
            }

            if (step.InProcess is not null || step.Commands.Count == 0)
            {
                violations.Add($"'{step.Key}' sets CoveredBy='{step.CoveredBy}' without local Commands (or with InProcess)");
                continue;
            }

            foreach (var command in step.Commands)
            {
                if (!IsCommandCoveredByStep(command, coverStep, packageScripts, out string reason))
                {
                    violations.Add($"'{step.Key}' command '{command.Display}' is not covered by '{coverStep.Key}': {reason}");
                }
            }
        }

        return violations;
    }

    private static bool IsCommandCoveredByStep(
        CiCommand command,
        CiStep coverStep,
        IReadOnlyDictionary<string, string> packageScripts,
        out string reason)
    {
        if (coverStep.Commands.Any(c => Normalize(c.MatchText) == Normalize(command.MatchText) && c.ForwardsBaseRef == command.ForwardsBaseRef))
        {
            reason = "";
            return true;
        }

        string commandText = Normalize(command.MatchText);
        if (commandText.StartsWith("pnpm ", StringComparison.Ordinal))
        {
            foreach (var coverCmd in coverStep.Commands)
            {
                string coverText = Normalize(coverCmd.MatchText);
                if (coverText.StartsWith("pnpm ", StringComparison.Ordinal))
                {
                    string scriptName = coverText["pnpm ".Length..].Trim();
                    if (packageScripts.TryGetValue(scriptName, out string? scriptBody))
                    {
                        var chainedCommands = scriptBody
                            .Split("&&", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Select(Normalize);
                        if (chainedCommands.Contains(commandText, StringComparer.Ordinal))
                        {
                            reason = "";
                            return true;
                        }
                    }
                }
            }
        }

        if (TryExtractSingleCheckGate(command, out string? gateName))
        {
            var resolvedGate = ResolveQualityGate(gateName!);
            if (resolvedGate is null)
            {
                reason = $"unknown quality gate '{gateName}'";
                return false;
            }

            foreach (var coverCmd in coverStep.Commands)
            {
                if (!TryExtractFullCheckExclusions(coverCmd, out var excludedGates))
                {
                    continue;
                }

                var resolvedExcluded = new HashSet<string>(StringComparer.Ordinal);
                foreach (string excluded in excludedGates)
                {
                    var excludedGate = ResolveQualityGate(excluded);
                    if (excludedGate is null)
                    {
                        reason = $"covering command '{coverCmd.Display}' excludes unknown gate '{excluded}'";
                        return false;
                    }

                    resolvedExcluded.Add(excludedGate.Name);
                }

                if (resolvedExcluded.Contains(resolvedGate.Name))
                {
                    reason = $"covering command '{coverCmd.Display}' excludes gate '{resolvedGate.Name}'";
                    return false;
                }

                if (command.ForwardsBaseRef && !coverCmd.ForwardsBaseRef)
                {
                    reason = $"covered command forwards --base, but covering command '{coverCmd.Display}' does not";
                    return false;
                }

                reason = "";
                return true;
            }

            reason = $"no full 'cadence check' command in '{coverStep.Key}' covers gate '{resolvedGate.Name}'";
            return false;
        }

        reason = $"no matching command in '{coverStep.Key}'";
        return false;
    }

    private static bool TryExtractSingleCheckGate(CiCommand command, out string? gateName)
    {
        gateName = null;
        var checkArgs = ExtractCliArgumentsAfterCheck(command);
        if (checkArgs is null || checkArgs.Count != 1 || checkArgs[0].StartsWith('-'))
        {
            return false;
        }

        gateName = checkArgs[0];
        return true;
    }

    private static bool TryExtractFullCheckExclusions(CiCommand command, out List<string> excludedGates)
    {
        excludedGates = [];
        var checkArgs = ExtractCliArgumentsAfterCheck(command);
        if (checkArgs is null)
        {
            return false;
        }

        int index = 0;
        while (index < checkArgs.Count)
        {
            if (checkArgs[index] is "--exclude" or "-e" && index + 1 < checkArgs.Count)
            {
                excludedGates.Add(checkArgs[index + 1]);
                index += 2;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<string>? ExtractCliArgumentsAfterCheck(CiCommand command)
    {
        if (command.FileName == "node"
            && command.Arguments.Count >= 2
            && command.Arguments[0] == "scripts/run-cli.js"
            && command.Arguments[1] == "check")
        {
            return [.. command.Arguments.Skip(2)];
        }

        if (command.FileName == "dotnet")
        {
            int separator = -1;
            for (int i = 0; i < command.Arguments.Count; i++)
            {
                if (command.Arguments[i] == "--")
                {
                    separator = i;
                    break;
                }
            }

            if (separator >= 0
                && separator + 1 < command.Arguments.Count
                && command.Arguments[separator + 1] == "check")
            {
                return [.. command.Arguments.Skip(separator + 2)];
            }
        }

        return null;
    }

    private static QualityGate? ResolveQualityGate(string rawName)
    {
        string normalized = rawName.Trim().ToLowerInvariant().Replace('_', '-');
        return QualityGates.All.FirstOrDefault(
            g => g.AllNames.Any(alias => string.Equals(alias, normalized, StringComparison.OrdinalIgnoreCase)));
    }

    private static IReadOnlyDictionary<string, string> LoadRootPackageScripts()
    {
        string packageJsonPath = Path.Combine(RepoRoot(), "package.json");
        var root = JsonNode.Parse(File.ReadAllText(packageJsonPath))!.AsObject();
        var scriptsObj = root["scripts"]!.AsObject();
        var scripts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in scriptsObj)
        {
            if (value is not null)
            {
                scripts[name] = value.GetValue<string>();
            }
        }

        return scripts;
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

    [Fact]
    public void ContainerSecurityJob_MatchesWorkflowMatrixTrivySettingsAndClassifyTriggerGlobs()
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        string raw = string.Join('\n', lines);
        string nightlyRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "nightly-assurance.yml"));

        var containerJob = CiPlan.Jobs.Single(j => j.Key == CiPlan.ContainerSecurityJobKey);
        containerJob.Needs.Should().Equal("classify", "container-security-preflight");
        CiPlan.ActiveContainerScanTargets.Should().HaveCount(6);
        CiPlan.ContainerScanTargets.Should().HaveCount(18);

        var staticAndLintJob = CiPlan.Jobs.Single(j => j.Key == "static-and-lint");
        var composeStep = staticAndLintJob.Steps.Single(s => s.Name == "Validate Docker Compose configuration");
        composeStep.RequiredTool.Should().Be("docker");
        composeStep.NeedsDocker.Should().BeFalse();
        composeStep.Commands.Select(c => c.Display).Should().Equal(
            "docker compose -f docker/docker-compose.yml config -q");

        containerJob.Steps.Should().NotContain(s => s.Name == "Validate Docker Compose configuration");

        var buildStep = containerJob.Steps.Single(s => s.Name == "Build container image for security scan");
        buildStep.NeedsDocker.Should().BeTrue();
        buildStep.Commands.Select(c => c.Display).Should().Equal(
            CiPlan.ContainerScanTargets.Select(t => string.IsNullOrEmpty(t.AppName)
                ? $"docker build -t {t.ImageTag} -f {t.Dockerfile} {t.Context}"
                : $"docker build -t {t.ImageTag} -f {t.Dockerfile} --target runtime --build-arg APP_NAME={t.AppName} {t.Context}"));

        var scanStep = containerJob.Steps.Single(s => s.Name == "Run container vulnerability scan");
        scanStep.RequiredTool.Should().Be("trivy");
        scanStep.NeedsDocker.Should().BeTrue();
        scanStep.Commands.Select(c => c.Display).Should().Equal(
            CiPlan.ContainerScanTargets.Select(t =>
                $"trivy image --exit-code 1 --ignore-unfixed --pkg-types os,library --severity CRITICAL,HIGH {t.ImageTag}"));

        var sarifStep = containerJob.Steps.Single(s => s.Name == "Upload Trivy scan results to GitHub Security tab");
        sarifStep.NotRunLocally.Should().NotBeNullOrWhiteSpace();

        raw.Should().Contain("matrix: ${{ fromJson(needs.classify.outputs.container_matrix ||");
        foreach (var target in CiPlan.ActiveContainerScanTargets)
        {
            raw.Should().Contain($"\"target\":\"{target.Target}\"");
        }

        foreach (var target in CiPlan.ContainerScanTargets)
        {
            nightlyRaw.Should().Contain($"- target: {target.Target}");
            nightlyRaw.Should().Contain($"context: {target.Context}");
            nightlyRaw.Should().Contain($"dockerfile: {target.Dockerfile}");
        }

        string buildxActionRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "actions", "docker-buildx-cached", "action.yml"));
        buildxActionRaw.Should().Contain("docker/setup-buildx-action@")
            .And.Contain("mirror.gcr.io/moby/buildkit:buildx-stable-1@sha256:")
            .And.Contain("docker/build-push-action@")
            .And.Contain("cache-from: type=gha,scope=dotnet-restore")
            .And.Contain("cache-to: type=gha,scope=dotnet-restore,mode=max")
            .And.Contain("inputs.file == 'docker/Dockerfile.dotnet' && 'type=gha,scope=dotnet-restore' || ''")
            .And.Contain("type=gha,scope=img-${{ inputs.target-name }}")
            .And.Contain("cache-to: type=gha,scope=img-${{ inputs.target-name }},mode=min");

        raw.Should().Contain("docker compose -f docker/docker-compose.yml config -q")
            .And.Contain("container-security-preflight:")
            .And.Contain("needs: [classify, container-security-preflight]")
            .And.Contain("needs.container-security-preflight.result == 'success' || needs.container-security-preflight.result == 'skipped'")
            .And.Contain("contains(needs.classify.outputs.container_matrix, 'docker/Dockerfile.dotnet')")
            .And.Contain("uses: ./.github/actions/docker-buildx-cached")
            .And.Contain("mode: preflight-restore")
            .And.Contain("mode: build")
            .And.Contain("target-name: ${{ matrix.target }}")
            .And.NotContain("docker/setup-buildx-action@")
            .And.NotContain("docker/build-push-action@")
            .And.Contain("exit-code: \"1\"")
            .And.Contain("ignore-unfixed: true")
            .And.Contain("vuln-type: \"os,library\"")
            .And.Contain("severity: \"CRITICAL,HIGH\"")
            .And.Contain("limit-severities-for-sarif: true");

        nightlyRaw.Should().Contain("container-scan-preflight:")
            .And.Contain("needs: [container-scan-preflight]")
            .And.Contain("docker compose -f docker/docker-compose.yml config -q")
            .And.Contain("uses: ./.github/actions/docker-buildx-cached")
            .And.Contain("mode: preflight-restore")
            .And.Contain("mode: build")
            .And.Contain("target-name: ${{ matrix.target }}")
            .And.NotContain("docker/setup-buildx-action@")
            .And.NotContain("docker/build-push-action@")
            .And.Contain("cron: \"0 4 * * *\"")
            .And.Contain("cron: \"0 3 1 1,4,7,10 *\"")
            .And.Contain("annex11-rehearsal:");
        File.Exists(Path.Combine(RepoRoot(), ".github", "workflows", "annex11-recovery-rehearsal.yml")).Should().BeFalse();

        var excludedLine = lines
            .Select(l => l.Trim())
            .Single(l => l.StartsWith("packages/cli/**/*.cs", StringComparison.Ordinal) && l.EndsWith(')'));
        var workflowExcludedGlobs = excludedLine.TrimEnd(')').Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        CiPlan.ContainerScanExcludedGlobs.Should().Equal(workflowExcludedGlobs);

        var triggerLine = lines
            .Select(l => l.Trim())
            .Single(l => l.StartsWith("docker/Dockerfile.dotnet|docker/sce/python/*|", StringComparison.Ordinal) && l.EndsWith(')'));
        var workflowGlobs = triggerLine.TrimEnd(')').Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        CiPlan.ContainerScanTriggerGlobs.Should().Equal(workflowGlobs);

        CiPlan.IsContainerScanTrigger("apps/gateway/src/Program.cs").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("packages/kernel/src/Cadence.Kernel.Domain/Entity.cs").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("packages/tooling_core/src/Services/Sample.cs").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("packages/cli/src/Cadence.Cli.csproj").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("platform/host/Cadence.Platform.Host/Program.cs").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("products/beacon/portal/Program.cs").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("docker/Dockerfile.dotnet").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("docker/sce/python/Dockerfile").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("docker/sce/r/Dockerfile").Should().BeTrue();
        CiPlan.IsContainerScanTrigger(".dockerignore").Should().BeTrue();
        CiPlan.IsContainerScanTrigger(".github/workflows/ci.yml").Should().BeTrue();
        CiPlan.IsContainerScanTrigger(".github/actions/docker-buildx-cached/action.yml").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("Cadence.slnx").Should().BeTrue();
        CiPlan.IsContainerScanTrigger(".editorconfig").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("BannedSymbols.txt").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("tests/architecture/BannedSymbols.Http.txt").Should().BeTrue();
        CiPlan.IsContainerScanTrigger(".config/dotnet-tools.json").Should().BeTrue();
        CiPlan.IsContainerScanTrigger(".github/actions/setup-dotnet/action.yml").Should().BeFalse();
        CiPlan.IsContainerScanTrigger(".github/dependabot.yml").Should().BeFalse();
        CiPlan.IsContainerScanTrigger("docker/docker-compose.yml").Should().BeFalse();
        CiPlan.IsContainerScanTrigger("docker/docker-compose.tls.yml").Should().BeFalse();
        CiPlan.IsContainerScanTrigger("docker/cadence-realm.json").Should().BeFalse();
        CiPlan.IsContainerScanTrigger("docker/nginx/default.conf").Should().BeFalse();
        CiPlan.IsContainerScanTrigger("packages/cli/src/Services/CiPlan.cs").Should().BeFalse();
        CiPlan.IsContainerScanTrigger("package.json").Should().BeFalse();
        CiPlan.IsContainerScanTrigger("apps/web/package.json").Should().BeFalse();
        CiPlan.IsContainerScanTrigger("pnpm-lock.yaml").Should().BeFalse();
        CiPlan.IsContainerScanTrigger("tests/Cadence.UnitTests/SampleTests.cs").Should().BeFalse();
    }

    [Fact]
    public void NightlyAssuranceAndCodeQl_BoundMatrixParallelismIsolateJobConcurrencyAndStaggerSchedule()
    {
        string nightlyRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "nightly-assurance.yml"));
        string codeqlRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "codeql.yml"));

        int legacyStart = nightlyRaw.IndexOf("  legacy-container-scan:", StringComparison.Ordinal);
        int annexStart = nightlyRaw.IndexOf("  annex11-rehearsal:", StringComparison.Ordinal);
        legacyStart.Should().BeGreaterThan(0);
        annexStart.Should().BeGreaterThan(legacyStart);

        string headerSection = nightlyRaw[..legacyStart];
        string legacySection = nightlyRaw[legacyStart..annexStart];
        string annexSection = nightlyRaw[annexStart..];

        headerSection.Should().NotContain("concurrency:");
        headerSection.Should().NotContain("run_annex11_rehearsal");
        headerSection.Should().Contain("target_suite:")
            .And.Contain("type: choice")
            .And.Contain("default: container-scan")
            .And.Contain("- container-scan")
            .And.Contain("- annex11-rehearsal")
            .And.Contain("- all");

        legacySection.Should().Contain("max-parallel: 6")
            .And.Contain("fail-fast: false")
            .And.Contain("timeout-minutes: 30")
            .And.Contain("group: nightly-assurance-container-scan-${{ github.ref }}-${{ matrix.target }}")
            .And.Contain("cancel-in-progress: false")
            .And.Contain("(inputs.target_suite == 'container-scan' || inputs.target_suite == 'all')");

        annexSection.Should().Contain("group: nightly-assurance-annex11-rehearsal-${{ github.ref }}")
            .And.Contain("cancel-in-progress: false")
            .And.Contain("(inputs.target_suite == 'annex11-rehearsal' || inputs.target_suite == 'all')")
            .And.NotContain("run_annex11_rehearsal");

        codeqlRaw.Should().Contain("cron: \"17 6 * * 1\"");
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


    private static IEnumerable<(CiJob Job, CiStep Step, WorkflowStep WorkflowStep)> PlanStepsWithWorkflowSteps() =>
        CiPlan.Jobs.SelectMany(job => job.Steps.Select(step =>
            (job, step, WorkflowJobFor(job).Steps.Single(s => s.Name == step.Name))));

    private static WorkflowJob WorkflowJobFor(CiJob job) => Workflow.Single(w => w.Key == job.Key);

    /// <summary>Where a shell line stops being the command: <c>||</c>, <c>&amp;&amp;</c>, a pipe or a redirection.</summary>
    [GeneratedRegex(@" (\|\||&&|\||2>|>)")]
    private static partial Regex ShellControl();

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, SolutionManifestParser.DefaultSolutionFileName)))
        {
            dir = Directory.GetParent(dir)?.FullName ?? throw new InvalidOperationException("Cadence.slnx not found above the test output.");
        }

        return dir;
    }
}
