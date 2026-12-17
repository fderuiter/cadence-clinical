using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Primitives;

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

    private static readonly IReadOnlyList<WorkflowJob> Workflow = ParseWorkflow(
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

    private static bool IsCheckedWorkflowCommand(string line) =>
        line == "actionlint"
        || line.StartsWith("actionlint ", StringComparison.Ordinal)
        || line == "hadolint"
        || line.StartsWith("hadolint ", StringComparison.Ordinal)
        || line == "shellcheck"
        || line.StartsWith("shellcheck ", StringComparison.Ordinal)
        || line.StartsWith("docker ", StringComparison.Ordinal)
        || line == "trivy"
        || line.StartsWith("trivy ", StringComparison.Ordinal)
        || line.StartsWith("dotnet ", StringComparison.Ordinal)
        || line.StartsWith("pnpm ", StringComparison.Ordinal)
        || line.StartsWith("node ", StringComparison.Ordinal)
        || line.StartsWith("bash ", StringComparison.Ordinal)
        || (line.StartsWith("python3 ", StringComparison.Ordinal)
            && !line.StartsWith("python3 -m venv ", StringComparison.Ordinal)
            && !line.StartsWith("python3 -m pip ", StringComparison.Ordinal))
        || line.StartsWith("git diff --exit-code", StringComparison.Ordinal);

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
        workflowLine.Contains("--base ", StringComparison.Ordinal)
        || ((workflowLine.Contains("\"${SCOPE_ARGS[@]}\"", StringComparison.Ordinal)
                || workflowLine.Contains("${SCOPE_ARGS[@]}", StringComparison.Ordinal))
            && stepRun.Contains("--base ", StringComparison.Ordinal));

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
            "container-security",
            "unit-tests",
            "dotnet-test-unit",
            "dotnet-test-postgres-shard",
            "dotnet-test-postgres",
            "e2e-static-a11y",
            "e2e-live-stack",
            "compliance");

        var parsed = ParseWorkflow(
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
        var parsed = ParseWorkflow(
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
        var parsed = ParseWorkflow(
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
        var parsed = ParseWorkflow(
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
        containerJob.Needs.Should().Equal("classify");
        CiPlan.ActiveContainerScanTargets.Should().HaveCount(6);
        CiPlan.ContainerScanTargets.Should().HaveCount(21);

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

        raw.Should().Contain("docker compose -f docker/docker-compose.yml config -q")
            .And.Contain("docker/setup-buildx-action@")
            .And.Contain("docker/build-push-action@")
            .And.Contain("cache-from: type=gha,scope=img-${{ matrix.target }}")
            .And.Contain("cache-to: type=gha,scope=img-${{ matrix.target }},mode=${{ github.event_name == 'pull_request' && 'min' || 'max' }}")
            .And.Contain("exit-code: \"1\"")
            .And.Contain("ignore-unfixed: true")
            .And.Contain("vuln-type: \"os,library\"")
            .And.Contain("severity: \"CRITICAL,HIGH\"")
            .And.Contain("limit-severities-for-sarif: true");

        nightlyRaw.Should().Contain("container-scan-preflight:")
            .And.Contain("needs: [container-scan-preflight]")
            .And.Contain("docker compose -f docker/docker-compose.yml config -q")
            .And.Contain("cache-from: type=gha,scope=dotnet-restore")
            .And.Contain("cache-to: type=gha,scope=dotnet-restore,mode=max")
            .And.Contain("type=gha,scope=img-${{ matrix.target }}")
            .And.Contain("cache-to: type=gha,scope=img-${{ matrix.target }},mode=min")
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
        CiPlan.IsContainerScanTrigger("Cadence.slnx").Should().BeTrue();
        CiPlan.IsContainerScanTrigger(".editorconfig").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("BannedSymbols.txt").Should().BeTrue();
        CiPlan.IsContainerScanTrigger("tests/architecture/BannedSymbols.Http.txt").Should().BeTrue();
        CiPlan.IsContainerScanTrigger(".config/dotnet-tools.json").Should().BeTrue();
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
            .And.Contain("group: nightly-assurance-container-scan-${{ github.ref }}")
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

    [Fact]
    public void WorkflowTriggersAndConcurrency_IncludeVersionTagsAndProtectPushRunsFromCancellation()
    {
        string raw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));

        raw.Should().MatchRegex(@"push:\s+branches:\s+\[""?main""?,\s*""?release/\*""?\]\s+tags:\s+\[""v\*"",\s*""qualification-v\*""\]");
        raw.Should().Contain("cancel-in-progress: ${{ github.event_name == 'pull_request' }}");
    }

    [Fact]
    public void ReleaseAndDocsCallerJobs_DependIndependentlyOnEveryPushValidationJob()
    {
        string[] expectedValidationNeeds =
        [
            "static-and-lint",
            "repo-quality",
            "dotnet-build",
            "dotnet-quality",
            "native-aot-build",
            "docs-build",
            "security",
            "container-security",
            "unit-tests",
            "dotnet-test-unit",
            "dotnet-test-postgres",
            "e2e-static-a11y",
            "e2e-live-stack",
            "compliance",
        ];

        var releaseJob = Workflow.Single(j => j.Key == "release-and-archive");
        var deployDocsJob = Workflow.Single(j => j.Key == "deploy-docs");

        releaseJob.Needs.Should().Equal(expectedValidationNeeds);
        deployDocsJob.Needs.Should().Equal(expectedValidationNeeds,
            "deploy-docs must gate on push validation jobs independently of release-and-archive");
        releaseJob.If.Should().Contain("refs/heads/main")
            .And.Contain("refs/heads/release/")
            .And.Contain("refs/tags/v")
            .And.Contain("github.event_name == 'workflow_dispatch'");
        deployDocsJob.If.Should().Contain("refs/heads/main")
            .And.Contain("github.event_name == 'workflow_dispatch'")
            .And.NotContain("release-and-archive");
    }

    [Fact]
    public void ComplianceAndQualityJobs_WireBrowserEvidence_AndGateSnapshotModeOnOwnerProvenanceAndTrailer()
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        var complianceJob = Workflow.Single(j => j.Key == "compliance");
        complianceJob.Needs.Should().Equal("classify", "native-aot-build", "unit-tests", "dotnet-test-unit", "dotnet-test-postgres", "e2e-static-a11y", "e2e-live-stack");
        complianceJob.If.Should().Contain("needs.e2e-static-a11y.result == 'success'")
            .And.Contain("needs.e2e-live-stack.result == 'success'")
            .And.Contain("needs.dotnet-test-unit.outputs.test_outcome == 'success'")
            .And.Contain("needs.dotnet-test-postgres.outputs.test_outcome == 'success'");

        var complianceBlocks = ExtractJobStepBlocks(lines, "compliance");
        string downloadDotnetUnitBlock = complianceBlocks.Single(b => b.Contains("- name: Download .NET Unit Test Evidence", StringComparison.Ordinal));
        downloadDotnetUnitBlock.Should().Contain("uses: ./.github/actions/download-verified-artifact")
            .And.Contain("artifact-name: ${{ needs.dotnet-test-unit.outputs.evidence_artifact_name }}")
            .And.Contain("expected-prefix: gxp-dotnet-unit-test-evidence")
            .And.Contain("path: TestResults/gxp/dotnet-unit");
        string downloadDotnetPostgresBlock = complianceBlocks.Single(b => b.Contains("- name: Download .NET PostgreSQL Test Evidence", StringComparison.Ordinal));
        downloadDotnetPostgresBlock.Should().Contain("uses: ./.github/actions/download-verified-artifact")
            .And.Contain("artifact-name: ${{ needs.dotnet-test-postgres.outputs.evidence_artifact_name }}")
            .And.Contain("expected-prefix: gxp-test-evidence")
            .And.Contain("path: TestResults/gxp");
        string downloadStaticBrowserBlock = complianceBlocks.Single(b => b.Contains("- name: Download Static Browser Test Evidence", StringComparison.Ordinal));
        downloadStaticBrowserBlock.Should().Contain("uses: ./.github/actions/download-verified-artifact")
            .And.Contain("artifact-name: ${{ needs.e2e-static-a11y.outputs.evidence_artifact_name }}")
            .And.Contain("expected-prefix: gxp-browser-static-test-evidence")
            .And.Contain("path: TestResults/gxp/browser-static");
        string downloadBrowserBlock = complianceBlocks.Single(b => b.Contains("- name: Download Browser Test Evidence", StringComparison.Ordinal));
        downloadBrowserBlock.Should().Contain("uses: ./.github/actions/download-verified-artifact")
            .And.Contain("artifact-name: ${{ needs.e2e-live-stack.outputs.evidence_artifact_name }}")
            .And.Contain("expected-prefix: gxp-browser-test-evidence")
            .And.Contain("path: TestResults/gxp/browser");
        string verifyDownloadedTrxBlock = complianceBlocks.Single(b => b.Contains("- name: Verify Downloaded .NET TRX Evidence", StringComparison.Ordinal));
        verifyDownloadedTrxBlock.Should().Contain("bash scripts/check-dotnet-unit-test-results.sh TestResults/gxp/dotnet-unit")
            .And.Contain("bash scripts/check-database-test-results.sh");

        string generateReportsBlock = complianceBlocks.Single(b => b.Contains("- name: Generate Compliance Reports", StringComparison.Ordinal));
        generateReportsBlock.Should().Contain("REPO_FULL_NAME: ${{ github.repository }}")
            .And.Contain("PR_HEAD_REPO: ${{ github.event.pull_request.head.repo.full_name }}")
            .And.Contain("PR_USER_LOGIN: ${{ github.event.pull_request.user.login }}")
            .And.Contain("REPO_OWNER: ${{ github.repository_owner }}")
            .And.Contain("trailers:key=Gxp-Snapshot,valueonly,unfold")
            .And.Contain("export CADENCE_GXP_SNAPSHOT=\"1\"")
            .And.Contain("$GITHUB_ENV");

        var repoQualityBlocks = ExtractJobStepBlocks(lines, "repo-quality");
        string sentinelsBlock = repoQualityBlocks.Single(b => b.Contains("- name: Run repository quality sentinels", StringComparison.Ordinal));
        sentinelsBlock.Should().Contain("REPO_FULL_NAME: ${{ github.repository }}")
            .And.Contain("PR_HEAD_REPO: ${{ github.event.pull_request.head.repo.full_name }}")
            .And.Contain("PR_USER_LOGIN: ${{ github.event.pull_request.user.login }}")
            .And.Contain("REPO_OWNER: ${{ github.repository_owner }}")
            .And.Contain("trailers:key=Gxp-Snapshot,valueonly,unfold")
            .And.Contain("export CADENCE_GXP_SNAPSHOT=\"1\"")
            .And.Contain("--exclude dotnet-format")
            .And.Contain("--exclude dotnet-format-style")
            .And.Contain("--exclude openapi")
            .And.Contain("--exclude schema-doc");
        repoQualityBlocks.Should().ContainSingle(b => b.Contains("- name: Upload Duplication Summary", StringComparison.Ordinal));

        var dotnetQualityJob = Workflow.Single(j => j.Key == "dotnet-quality");
        var dotnetSentinelsStep = dotnetQualityJob.Steps.Single(s => s.Name == "Run .NET quality sentinels");
        dotnetSentinelsStep.Run.Should().Contain("check dotnet-format")
            .And.Contain("check dotnet-format-style")
            .And.Contain("check openapi")
            .And.Contain("check schema-doc")
            .And.NotContain("--exclude");
    }

    [Fact]
    public void DownstreamWorkflows_AreWorkflowCallOnly_AndProductionPipelinePublishesImmutableReleaseEvidence()
    {
        string deployDocsRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "deploy-docs.yml"));
        deployDocsRaw.Should().Contain("workflow_call:")
            .And.NotContain("workflow_dispatch")
            .And.NotContain("CADENCE_DOCS_SKIP_CHECKS");

        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "production-pipeline.yml"));
        string raw = string.Join('\n', lines);

        raw.Should().Contain("workflow_call:")
            .And.NotContain("workflow_dispatch:")
            .And.NotContain("github.event_name == 'workflow_call'",
                "reusable workflows inherit the caller's push or workflow_dispatch event_name in GitHub Actions")
            .And.Contain("retention-days: 400");

        var parsedJobs = ParseWorkflow(lines);
        var releaseJob = parsedJobs.Single(j => j.Key == "release-and-archive");
        var downloadDotnetStep = releaseJob.Steps.Single(s => s.Name == "Download Verified .NET Test Evidence");
        var downloadBrowserStep = releaseJob.Steps.Single(s => s.Name == "Download Verified Browser-to-Database Test Evidence");
        var verifyEvidenceStep = releaseJob.Steps.Single(s => s.Name == "Verify Combined Database and Browser Test Evidence");
        var generateStep = releaseJob.Steps.Single(s => s.Name == "Generate GxP Reports");

        downloadDotnetStep.Uses.Should().Be("./.github/actions/download-verified-artifact");
        downloadBrowserStep.Uses.Should().Be("./.github/actions/download-verified-artifact");
        verifyEvidenceStep.Run.Should().Contain("bash scripts/check-dotnet-unit-test-results.sh TestResults/gxp/dotnet-unit")
            .And.Contain("bash scripts/check-database-test-results.sh");

        int verifyIndex = releaseJob.Steps.IndexOf(verifyEvidenceStep);
        int generateIndex = releaseJob.Steps.IndexOf(generateStep);
        verifyIndex.Should().BeLessThan(generateIndex,
            "combined .NET and browser TRX evidence must be verified before committed docs/SDLC reports are deleted");
        generateStep.Run.Should().Contain("rm -f docs/SDLC/Requirements_Traceability_Matrix.md docs/SDLC/IQ_OQ_PQ_Execution_Report.md")
            .And.Contain("node scripts/run-cli.js gxp snapshot --results-dir TestResults/gxp");

        var rehearsalJob = parsedJobs.Single(j => j.Key == "annex11-recovery-rehearsal");
        rehearsalJob.If.Should().Be("startsWith(github.ref, 'refs/heads/release/') || startsWith(github.ref, 'refs/tags/v')");

        var containerPublishJob = parsedJobs.Single(j => j.Key == "publish-container-images");
        containerPublishJob.Needs.Should().Equal("preflight-release-envelope", "release-and-archive", "annex11-recovery-rehearsal");
        containerPublishJob.If.Should().Be("startsWith(github.ref, 'refs/tags/v')");

        var githubReleaseJob = parsedJobs.Single(j => j.Key == "publish-github-release");
        githubReleaseJob.Needs.Should().Equal("release-and-archive", "publish-container-images");
        githubReleaseJob.If.Should().Be("startsWith(github.ref, 'refs/tags/v')");
        githubReleaseJob.Steps.Single(s => s.Name == "Publish Immutable GitHub Release")
            .Run.Should().Contain("gh release create")
            .And.Contain("--verify-tag");

        string catalogPath = Path.Combine(RepoRoot(), "scripts", "release-container-targets.json");
        File.Exists(catalogPath).Should().BeTrue("release workflows must share a single canonical container target catalog");
        using var catalogDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(catalogPath));
        string[] catalogTargets = catalogDoc.RootElement
            .EnumerateArray()
            .Select(e => e.GetProperty("target").GetString() ?? string.Empty)
            .ToArray();
        catalogTargets.Should().Equal("beacon-portal", "gateway", "kernel-api", "platform-host", "sce-python", "sce-r");

        raw.Should().Contain("scripts/release-container-targets.json")
            .And.Contain("matrix: ${{ fromJson(needs.preflight-release-envelope.outputs.promote_matrix) }}");

        string qualifyRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "qualify-release-candidate.yml"));
        qualifyRaw.Should().Contain("scripts/release-container-targets.json")
            .And.Contain("matrix: ${{ fromJson(needs.preflight-qualification.outputs.container_matrix) }}")
            .And.Contain("docker/setup-buildx-action@")
            .And.Contain("docker/build-push-action@")
            .And.Contain("cache-from: type=gha,scope=img-${{ matrix.target }}")
            .And.Contain("cache-to: type=gha,scope=img-${{ matrix.target }},mode=max")
            .And.Contain("provenance: false");
    }

    [Fact]
    public void DeployDocsWorkflow_ConsumesPreBuiltVitePressArtifactViaWorkflowCall()
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "deploy-docs.yml"));
        string raw = string.Join('\n', lines);

        raw.Should().NotContain("github.event_name == 'workflow_call'",
            "reusable workflows inherit the caller's push or workflow_dispatch event_name in GitHub Actions");
        raw.Should().NotContain("pnpm docs:build",
            "deploy-docs must reuse the pre-built docs-build artifact instead of running a redundant VitePress build");
        raw.Should().NotContain("CADENCE_DOCS_SKIP_CHECKS");

        var buildBlocks = ExtractJobStepBlocks(lines, "build");
        string validateDocsBlock = buildBlocks.Single(b => b.Contains("- name: Validate VitePress Documentation Artifact Provenance", StringComparison.Ordinal));
        validateDocsBlock.Should().Contain("ARTIFACT_NAME: ${{ inputs.docs_artifact_name }}")
            .And.Contain("^vitepress-dist-${EXPECTED_SHA}-${EXPECTED_RUN_ID}-[0-9]+$");
        string downloadDocsBlock = buildBlocks.Single(b => b.Contains("- name: Download VitePress Documentation Artifact", StringComparison.Ordinal));
        downloadDocsBlock.Should().Contain("actions/download-artifact@")
            .And.Contain("name: ${{ inputs.docs_artifact_name }}")
            .And.Contain("path: docs/.vitepress/dist");
        buildBlocks.Should().ContainSingle(b => b.Contains("actions/upload-pages-artifact@", StringComparison.Ordinal));
        buildBlocks.Should().ContainSingle(b => b.Contains("actions/attest-build-provenance@", StringComparison.Ordinal));

        string[] ciLines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        var docsBuildBlocks = ExtractJobStepBlocks(ciLines, "docs-build");
        docsBuildBlocks.Should().NotContain(
            b => b.Contains("setup-dotnet", StringComparison.Ordinal),
            "docs-build runs pnpm docs:build:ci and the Native AOT CLI binary without needing the .NET SDK");
        docsBuildBlocks.Should().ContainSingle(
            b => b.Contains("- name: Run documentation compilation", StringComparison.Ordinal)
                && b.Contains("run: pnpm docs:build:ci", StringComparison.Ordinal));
        string uploadDocsBlock = docsBuildBlocks.Single(b => b.Contains("- name: Upload VitePress Documentation Artifact", StringComparison.Ordinal));
        uploadDocsBlock.Should().Contain("actions/upload-artifact@")
            .And.Contain("name: vitepress-dist-${{ github.sha }}-${{ github.run_id }}-${{ github.run_attempt }}")
            .And.Contain("path: docs/.vitepress/dist")
            .And.Contain("if-no-files-found: error")
            .And.Contain("retention-days: 7");
    }

    [Fact]
    public void SetupDotnetSteps_AcrossAllWorkflows_IncludeCompleteNuGetCacheDependencyPaths()
    {
        string setupDotnetActionRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "actions", "setup-dotnet", "action.yml"));
        setupDotnetActionRaw.Should().Contain("actions/setup-dotnet@")
            .And.Contain("default: \"global.json\"")
            .And.Contain("global-json-file: ${{ inputs.global-json-file }}")
            .And.Contain("cache: true")
            .And.Contain("global.json")
            .And.Contain("Directory.Build.props")
            .And.Contain("Directory.Build.targets")
            .And.Contain("Directory.Packages.props")
            .And.Contain("NuGet.Config")
            .And.Contain("**/*.csproj");

        string workflowsDir = Path.Combine(RepoRoot(), ".github", "workflows");
        var workflowFiles = Directory.EnumerateFiles(workflowsDir, "*.yml")
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        int setupDotnetCount = 0;
        int cachedSetupDotnetCount = 0;
        var violations = new List<string>();
        foreach (string path in workflowFiles)
        {
            string fileName = Path.GetFileName(path);
            string[] lines = File.ReadAllLines(path);
            violations.AddRange(FindIncompleteSetupDotnetCaches(fileName, lines, out int countInFile, out int cachedInFile));
            setupDotnetCount += countInFile;
            cachedSetupDotnetCount += cachedInFile;
        }

        setupDotnetCount.Should().Be(14);
        cachedSetupDotnetCount.Should().Be(12);
        violations.Should().BeEmpty(
            "every restoring .NET setup step must enable NuGet caching (via ./.github/actions/setup-dotnet or complete cache-dependency-path), while non-restoring CLI artifact consumer jobs must disable cache");

        string[] driftedWorkflow =
        [
            "jobs:",
            "  sample:",
            "    steps:",
            "      - name: Setup .NET SDK",
            "        uses: actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6",
            "        with:",
            "          global-json-file: global.json",
            "          cache: true",
            "          cache-dependency-path: |",
            "            global.json",
            "            Directory.Build.props",
            "            Directory.Packages.props",
            "            **/*.csproj",
            "      - name: Build",
            "        run: dotnet build Cadence.slnx",
        ];

        FindIncompleteSetupDotnetCaches("sample.yml", driftedWorkflow, out int driftedCount, out int driftedCachedCount)
            .Should().Equal("sample.yml:sample (missing Directory.Build.targets, NuGet.Config)");
        driftedCount.Should().Be(1);
        driftedCachedCount.Should().Be(1);

        string[] unpopulatedCacheWorkflow =
        [
            "jobs:",
            "  static-and-lint:",
            "    steps:",
            "      - name: Setup .NET SDK",
            "        uses: ./.github/actions/setup-dotnet",
            "      - name: Run Markdown validation",
            "        run: node scripts/run-cli.js check markdown",
        ];

        FindIncompleteSetupDotnetCaches("ci.yml", unpopulatedCacheWorkflow, out _, out _)
            .Should().Equal("ci.yml:static-and-lint (sets cache: true without running dotnet)");
    }

    [Fact]
    public void NativeAotBuild_CachesPublishesAndSharesSingleCliArtifactAcrossDownstreamCliJobs()
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        string[] expectedDownstreamJobs = ["static-and-lint", "repo-quality", "docs-build", "security", "compliance"];

        string fetchCliActionRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "actions", "fetch-cadence-cli", "action.yml"));
        fetchCliActionRaw.Should().Contain("actions/download-artifact@")
            .And.Contain("^cadence-cli-${EXPECTED_SHA}-${EXPECTED_RUN_ID}-[0-9]+$")
            .And.Contain("name: ${{ inputs.artifact-name }}")
            .And.Contain("default: \"./bin\"")
            .And.Contain("chmod +x \"${CLI_DIR}/cadence\"");

        var jobsCachingCli = Workflow
            .Where(j => ExtractJobStepBlocks(lines, j.Key).Any(b => b.Contains("path: ./bin/cadence", StringComparison.Ordinal) && b.Contains("actions/cache@", StringComparison.Ordinal)))
            .Select(j => j.Key)
            .ToList();
        jobsCachingCli.Should().Equal("native-aot-build");

        var aotBlocks = ExtractJobStepBlocks(lines, "native-aot-build");
        string publishBlock = aotBlocks.Single(b => b.Contains("- name: Publish the CLI as Native AOT", StringComparison.Ordinal));
        publishBlock.Should().Contain("if: steps.cadence-cli-cache.outputs.cache-hit != 'true'")
            .And.Contain("dotnet publish packages/cli/src/Cadence.Cli.csproj -c Release -r linux-x64 -o ./bin");

        string uploadBlock = aotBlocks.Single(b => b.Contains("actions/upload-artifact@", StringComparison.Ordinal));
        uploadBlock.Should().Contain("name: cadence-cli-${{ github.sha }}-${{ github.run_id }}-${{ github.run_attempt }}")
            .And.Contain("path: ./bin/cadence")
            .And.Contain("if-no-files-found: error")
            .And.Contain("retention-days: 7");

        foreach (string downstream in expectedDownstreamJobs)
        {
            Workflow.Single(j => j.Key == downstream).Needs.Should().Contain("native-aot-build");
            CiPlan.Jobs.Single(j => j.Key == downstream).Needs.Should().Contain("native-aot-build");

            var stepBlocks = ExtractJobStepBlocks(lines, downstream);
            stepBlocks.Should().ContainSingle(b =>
                b.Contains("uses: ./.github/actions/fetch-cadence-cli", StringComparison.Ordinal)
                && b.Contains("artifact-name: ${{ needs.native-aot-build.outputs.cli_artifact_name }}", StringComparison.Ordinal));
            string.Join('\n', stepBlocks).Should().NotContain("steps.cadence-cli-cache");
        }

        Workflow.Single(j => j.Key == "compliance").If.Should().Contain("needs.native-aot-build.result == 'success'");

        var localAotPublish = CiPlan.Jobs.Single(j => j.Key == "native-aot-build")
            .Steps.Single(s => s.Name == "Publish the CLI as Native AOT");
        var publishCommand = localAotPublish.Commands.Should().ContainSingle().Subject;
        publishCommand.CiText.Should().Be("dotnet publish packages/cli/src/Cadence.Cli.csproj -c Release -r linux-x64 -o ./bin");
        publishCommand.Arguments.Take(5).Should().Equal(
            "publish",
            "packages/cli/src/Cadence.Cli.csproj",
            "-c",
            "Release",
            "-r");
        publishCommand.Arguments[5].Should().BeOneOf("linux-x64", "linux-arm64", "osx-x64", "osx-arm64", "win-x64", "win-arm64");
        publishCommand.Arguments.Skip(6).Should().Equal("-o", "./bin");

        var expectedCacheHit = new CiEnvironmentIfPassed(
            "native-aot-build/Publish the CLI as Native AOT",
            "CADENCE_CLI_CACHE_HIT",
            "true");
        string[] nodeCliDownstreamJobs = ["static-and-lint", "repo-quality", "docs-build", "security"];
        var nodeCliSteps = CiPlan.Jobs
            .Where(j => nodeCliDownstreamJobs.Contains(j.Key, StringComparer.Ordinal))
            .SelectMany(j => j.Steps)
            .Where(s => s.Commands.Any(c => c.FileName == "node" && c.Arguments.FirstOrDefault() == "scripts/run-cli.js"))
            .ToList();
        nodeCliSteps.Should().HaveCount(11);
        foreach (var step in nodeCliSteps)
        {
            step.EnvironmentIfPassed.Should().Contain(expectedCacheHit, $"{step.Job}/{step.Name} must reuse <worktreeRoot>/bin/cadence");
        }

        var unitTestsStep = CiPlan.Jobs.Single(j => j.Key == "unit-tests")
            .Steps.Single(s => s.Name == "Run frontend unit tests");
        unitTestsStep.Commands.Select(c => c.MatchText).Should().Equal(
            "pnpm -r test",
            "pnpm exec vitest run --config vitest.config.mjs");
    }

    private static List<string> FindIncompleteSetupDotnetCaches(string workflowFile, string[] lines, out int stepCount, out int cachedStepCount)
    {
        string[] requiredPaths =
        [
            "global.json",
            "Directory.Build.props",
            "Directory.Build.targets",
            "Directory.Packages.props",
            "NuGet.Config",
            "**/*.csproj",
        ];

        stepCount = 0;
        cachedStepCount = 0;
        var violations = new List<string>();
        foreach (var job in ParseWorkflow(lines))
        {
            bool restoresNuGet = job.Steps.Any(s =>
                (s.Run is not null &&
                 (s.Run.Contains("dotnet ", StringComparison.Ordinal) ||
                  s.Run.Contains("scripts/run-dotnet-test-tier.sh", StringComparison.Ordinal) ||
                  s.Run.Contains("scripts/run-postgres-test-shard.sh", StringComparison.Ordinal))) ||
                string.Equals(s.Uses, "github/codeql-action/analyze", StringComparison.Ordinal));
            var conditionalDotnetGuards = job.Steps
                .Where(s =>
                    (s.Run?.Contains("dotnet ", StringComparison.Ordinal) is true ||
                     s.Run?.Contains("scripts/run-dotnet-test-tier.sh", StringComparison.Ordinal) is true ||
                     s.Run?.Contains("scripts/run-postgres-test-shard.sh", StringComparison.Ordinal) is true) &&
                    !string.IsNullOrWhiteSpace(s.If) &&
                    !s.If.Trim().StartsWith("always()", StringComparison.Ordinal))
                .Select(s => s.If!.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            bool hasUnconditionalRestore = job.Steps.Any(s =>
                (string.IsNullOrWhiteSpace(s.If) || s.If.Trim().StartsWith("always()", StringComparison.Ordinal)) &&
                s.Run is not null &&
                (s.Run.Contains("dotnet ", StringComparison.Ordinal) ||
                 s.Run.Contains("scripts/run-dotnet-test-tier.sh", StringComparison.Ordinal) ||
                 s.Run.Contains("scripts/run-postgres-test-shard.sh", StringComparison.Ordinal)));

            foreach (string block in ExtractJobStepBlocks(lines, job.Key))
            {
                bool usesComposite = block.Contains("./.github/actions/setup-dotnet", StringComparison.Ordinal);
                bool usesDirect = block.Contains("actions/setup-dotnet@", StringComparison.Ordinal);
                if (!usesComposite && !usesDirect)
                {
                    continue;
                }

                stepCount++;
                var blockLines = block.Split('\n').Select(l => l.Trim()).ToHashSet(StringComparer.Ordinal);
                bool cacheDisabled = blockLines.Contains("cache: \"false\"") || blockLines.Contains("cache: 'false'") || blockLines.Contains("cache: false");
                bool hasCache = usesComposite ? !cacheDisabled : blockLines.Contains("cache: true");
                bool hasCachePaths = blockLines.Contains("cache-dependency-path: |") || requiredPaths.Any(blockLines.Contains);

                if (!restoresNuGet)
                {
                    if (hasCache || hasCachePaths)
                    {
                        violations.Add($"{workflowFile}:{job.Key} (sets cache: true without running dotnet)");
                    }

                    continue;
                }

                cachedStepCount++;
                var missing = new List<string>();
                if (!hasCache)
                {
                    missing.Add("cache: true");
                }

                if (usesDirect)
                {
                    missing.AddRange(requiredPaths.Where(p => !blockLines.Contains(p)));
                }

                if (!hasUnconditionalRestore && conditionalDotnetGuards.Count == 1 && !blockLines.Contains($"if: {conditionalDotnetGuards[0]}"))
                {
                    missing.Add($"if: {conditionalDotnetGuards[0]}");
                }

                if (missing.Count > 0)
                {
                    violations.Add($"{workflowFile}:{job.Key} (missing {string.Join(", ", missing)})");
                }
            }
        }

        return violations;
    }

    [Fact]
    public void AotRuntimeIdentifier_IsPortable()
    {
        CiPlan.AotRuntimeIdentifier.Should().MatchRegex("^(linux|osx|win)-(x64|arm64|x86|arm)$");
    }

    [Fact]
    public void LintAndStaticAndSecuritySteps_UseUnifiedPrettierIgnoreAndNonMutatingSecretGates()
    {
        var lintJob = CiPlan.Jobs.Single(j => j.Key == "static-and-lint");
        var styleStep = lintJob.Steps.Single(s => s.Name == "Run frontend style and lint");
        styleStep.Commands[0].Arguments.Should().Equal(
            "exec",
            "prettier",
            "--check",
            "--ignore-path",
            ".prettierignore",
            "**/*.{js,jsx,ts,tsx,mjs,cjs,mts,cts,vue,json,css,md,yaml,yml}");

        var securityJob = CiPlan.Jobs.Single(j => j.Key == "security");
        var secretStep = securityJob.Steps.Single(s => s.Name == "Run secret detection");
        secretStep.Commands.Select(c => c.Display).Should().Equal(
            "node scripts/run-cli.js check clean-secrets",
            "node scripts/run-cli.js check security");
    }

    [Fact]
    public void Workflows_UseCorepackActivationCliLinterGatesAndDirectGhApiWithoutRetiredThirdPartyActions()
    {
        string workflowsDir = Path.Combine(RepoRoot(), ".github", "workflows");
        var workflowContents = Directory.EnumerateFiles(workflowsDir, "*.yml")
            .ToDictionary(p => Path.GetFileName(p), File.ReadAllText, StringComparer.Ordinal);
        string actionsDir = Path.Combine(RepoRoot(), ".github", "actions");
        var actionContents = Directory.EnumerateFiles(actionsDir, "action.yml", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(RepoRoot(), p), File.ReadAllText, StringComparer.Ordinal);

        foreach (var (file, content) in workflowContents.Concat(actionContents))
        {
            content.Should().NotContain("pnpm/action-setup", $"{file} must activate pnpm via Corepack per ADR-2508");
            content.Should().NotContain("rhysd/actionlint", $"{file} must run actionlint via Cadence CLI linter provisioning");
            content.Should().NotContain("actions/github-script", $"{file} must avoid actions/github-script");
            content.Should().NotContain("UV_NO_SYNC", $"{file} must not retain retired UV_NO_SYNC residue");
            content.Should().NotContain("pip install detect-secrets", $"{file} must not install PyPI detect-secrets");
        }

        string setupNodeActionRaw = File.ReadAllText(Path.Combine(actionsDir, "setup-node-pnpm", "action.yml"));
        setupNodeActionRaw.Should().Contain(@"corepack enable --install-directory ""$HOME/.local/bin""");

        Regex.Matches(workflowContents["ci.yml"], @"uses: \./\.github/actions/setup-node-pnpm")
            .Should().HaveCount(8);
        Regex.Matches(workflowContents["deploy-docs.yml"], @"corepack enable --install-directory ""\$HOME/\.local/bin""")
            .Should().BeEmpty();
        Regex.Matches(workflowContents["production-pipeline.yml"], @"uses: \./\.github/actions/setup-node-pnpm")
            .Should().HaveCount(1);

        File.Exists(Path.Combine(workflowsDir, "web-ci.yml")).Should().BeFalse();
        File.Exists(Path.Combine(workflowsDir, "sync-adr-register.yml")).Should().BeFalse();
        File.Exists(Path.Combine(workflowsDir, "sync-parity-views.yml")).Should().BeFalse();
        File.Exists(Path.Combine(workflowsDir, "sanitize-bot-comment.yml")).Should().BeFalse();
        File.Exists(Path.Combine(workflowsDir, "repo-sync.yml")).Should().BeTrue();
    }

    [Fact]
    public void LightweightOrchestrationJobs_UseUbuntuSlimAndCiGateWritesStepSummary()
    {
        string workflowsDir = Path.Combine(RepoRoot(), ".github", "workflows");
        string ciRaw = File.ReadAllText(Path.Combine(workflowsDir, "ci.yml"));
        string conflictRaw = File.ReadAllText(Path.Combine(workflowsDir, "conflict-check.yml"));
        string repoSyncRaw = File.ReadAllText(Path.Combine(workflowsDir, "repo-sync.yml"));
        string stitchSyncRaw = File.ReadAllText(Path.Combine(workflowsDir, "stitch-sync.yml"));

        Regex.Matches(ciRaw, @"runs-on: ubuntu-slim").Should().HaveCount(3);
        conflictRaw.Should().Contain("runs-on: ubuntu-slim")
            .And.Contain("name: Check for Merge Conflicts");
        Regex.Matches(repoSyncRaw, @"runs-on: ubuntu-slim").Should().HaveCount(4);
        repoSyncRaw.Should().NotContain("repo-sync-${{ github.ref }}",
            "repo-sync.yml must serialize sync-adr, sync-parity, and sync-env independently so one target cannot cancel or replace another");
        repoSyncRaw.Should().Contain("group: sync-adr-register-${{ github.ref }}")
            .And.Contain("group: sync-parity-views-${{ github.ref }}")
            .And.Contain("group: sync-env-registry-${{ github.ref }}");
        Regex.Matches(repoSyncRaw, @"cancel-in-progress:\s*false").Should().HaveCount(3);
        stitchSyncRaw.Should().Contain("runs-on: ubuntu-slim");

        string[] ciLines = File.ReadAllLines(Path.Combine(workflowsDir, "ci.yml"));
        var ciGateBlocks = ExtractJobStepBlocks(ciLines, "ci-gate");
        ciGateBlocks.Should().ContainSingle(b => b.Contains("GITHUB_STEP_SUMMARY", StringComparison.Ordinal));
    }

    [Fact]
    public void SplitE2eJobs_ReuseDocsArtifactAndRunStaticA11yAndLiveStackSuitesInParallel()
    {
        var staticJob = CiPlan.Jobs.Single(j => j.Key == "e2e-static-a11y");
        staticJob.Needs.Should().Equal("classify", "docs-build");
        staticJob.Steps.Should().NotContain(s => s.Name == "Build Documentation Portal",
            "e2e-static-a11y reuses the pre-built docs-build VitePress artifact without rebuilding docs");

        var docsE2eStep = staticJob.Steps.Single(s => s.Name == "Run Documentation Portal E2E Accessibility Tests");
        docsE2eStep.Commands.Select(c => c.Display).Should().Equal("pnpm --filter subject-portal test:e2e:docs-portal");

        var liveJob = CiPlan.Jobs.Single(j => j.Key == "e2e-live-stack");
        liveJob.Needs.Should().Equal("classify", "dotnet-build");
        liveJob.Steps.Should().NotContain(s => s.Name == "Run Web Application E2E Workflow Tests",
            "e2e-live-stack gates solely on the multi-host PostgreSQL 18 live-stack E2E suite without DEMO_MODE=true MSW mocks");

        var liveStackStep = liveJob.Steps.Single(s => s.Name == "Run Live Postgres SigningProxy E2E Workflow Tests");
        liveStackStep.NeedsPostgres.Should().BeTrue();
        liveStackStep.Environment.Should().Contain("CADENCE_TEST_BROWSER", "1");

        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        var staticBlocks = ExtractJobStepBlocks(lines, "e2e-static-a11y");
        staticBlocks.Single(b => b.Contains("name: Download VitePress Documentation Artifact", StringComparison.Ordinal))
            .Should().Contain("uses: ./.github/actions/download-verified-artifact")
            .And.Contain("artifact-name: ${{ needs.docs-build.outputs.docs_artifact_name }}")
            .And.Contain("expected-prefix: vitepress-dist")
            .And.Contain("path: docs/.vitepress/dist");
        staticBlocks.Single(b => b.Contains("name: Run Documentation Portal E2E Accessibility Tests", StringComparison.Ordinal))
            .Should().Contain("run: pnpm --filter subject-portal test:e2e:docs-portal");
        staticBlocks.Single(b => b.Contains("name: Upload Verified Static Browser GxP Test Evidence", StringComparison.Ordinal))
            .Should().Contain("name: gxp-browser-static-test-evidence-${{ github.sha }}-${{ github.run_id }}-${{ github.run_attempt }}");

        var liveBlocks = ExtractJobStepBlocks(lines, "e2e-live-stack");
        liveBlocks.Should().NotContain(b => b.Contains("test:e2e:demo-workflows", StringComparison.Ordinal),
            "e2e-live-stack must not gate on DEMO_MODE=true MSW workflow tests");
        string liveStackBlock = liveBlocks
            .Single(b => b.Contains("name: Run Live Postgres SigningProxy E2E Workflow Tests", StringComparison.Ordinal));
        liveStackBlock.Should().Contain("FullyQualifiedName~LiveStackBrowserE2ETests");
        liveBlocks.Single(b => b.Contains("name: Upload Verified Browser GxP Test Evidence", StringComparison.Ordinal))
            .Should().Contain("name: gxp-browser-test-evidence-${{ github.sha }}-${{ github.run_id }}-${{ github.run_attempt }}");
    }

    [Fact]
    public void DotnetBuildAndShardedXunitJobs_CompileOnceInReleaseAndCoverEveryTestProjectInSolution()
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        string artifactActionRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "actions", "dotnet-build-artifact", "action.yml"));
        artifactActionRaw.Should().Contain("actions/upload-artifact@")
            .And.Contain("actions/download-artifact@")
            .And.Contain("artifact-name:")
            .And.Contain("^dotnet-build-out-${EXPECTED_SHA}-${EXPECTED_RUN_ID}-[0-9]+$")
            .And.Contain("dotnet-build-meta.env")
            .And.Contain("retention-days: 7")
            .And.Contain("Re-run all jobs")
            .And.Contain("if-no-files-found: error")
            .And.Contain("obj/project.assets.json")
            .And.Contain("obj/*.csproj.nuget.dgspec.json")
            .And.Contain("obj/*.csproj.nuget.g.props")
            .And.Contain("obj/*.csproj.nuget.g.targets")
            .And.NotContain("-o -name obj",
                "dotnet-build-artifact must exclude heavy obj/Release intermediate outputs and package only NuGet restore manifests")
            .And.Contain("tar --zstd -m -xf")
            .And.Contain("tar -m -xzf");

        var buildJob = Workflow.Single(j => j.Key == "dotnet-build");
        buildJob.Needs.Should().Equal("classify");
        var buildBlocks = ExtractJobStepBlocks(lines, "dotnet-build");
        buildBlocks.Single(b => b.Contains("name: Build .NET 11 Solution", StringComparison.Ordinal))
            .Should().Contain("dotnet build Cadence.slnx --configuration Release --no-restore -m -p:BuildInParallel=true")
            .And.Contain("dotnet build-server shutdown");
        buildBlocks.Single(b => b.Contains("name: Upload .NET Build Artifact", StringComparison.Ordinal))
            .Should().Contain("uses: ./.github/actions/dotnet-build-artifact")
            .And.Contain("mode: upload");

        foreach (string consumer in new[] { "dotnet-quality", "dotnet-test-unit", "dotnet-test-postgres-shard", "e2e-live-stack" })
        {
            Workflow.Single(j => j.Key == consumer).Needs.Should().Equal("classify", "dotnet-build");
            Workflow.Single(j => j.Key == consumer).If.Should().Contain("needs.dotnet-build.result == 'success'");
            var blocks = ExtractJobStepBlocks(lines, consumer);
            blocks.Should().NotContain(b => b.Contains("dotnet build Cadence.slnx", StringComparison.Ordinal),
                $"{consumer} must reuse the compiled Release build artifact instead of rebuilding Cadence.slnx");
            blocks.Single(b => b.Contains("name: Download .NET Build Artifact", StringComparison.Ordinal))
                .Should().Contain("uses: ./.github/actions/dotnet-build-artifact")
                .And.Contain("mode: download")
                .And.Contain("artifact-name: ${{ needs.dotnet-build.outputs.build_artifact_name }}");
        }

        // e2e-live-stack must invoke dotnet test with --no-build against the downloaded .NET Build Artifact.
        var liveStackBlocks = ExtractJobStepBlocks(lines, "e2e-live-stack");
        liveStackBlocks.Single(b => b.Contains("name: Run Browser-to-Database Correction Integration Test", StringComparison.Ordinal))
            .Should().Contain("dotnet test tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj --configuration Release --no-build");
        liveStackBlocks.Single(b => b.Contains("name: Run Live Postgres SigningProxy E2E Workflow Tests", StringComparison.Ordinal))
            .Should().Contain("dotnet test tests/Cadence.E2ETests/Cadence.E2ETests.csproj --configuration Release --no-build");

        // Architecture suites execute once (in dotnet-test-unit) and are not duplicated in dotnet-quality.
        var qualityBlocks = ExtractJobStepBlocks(lines, "dotnet-quality");
        qualityBlocks.Should().NotContain(b => b.Contains("Cadence.ArchitectureTests.csproj", StringComparison.Ordinal),
            "Cadence.ArchitectureTests runs once in dotnet-test-unit as the required execution and TRX evidence source");
        qualityBlocks.Should().NotContain(b => b.Contains("Cadence.Architecture.Tests.csproj", StringComparison.Ordinal),
            "Cadence.Architecture.Tests runs once in dotnet-test-unit as the required execution and TRX evidence source");

        // Verify convention-driven dynamic discovery runner is used for both unit and postgres tiers.
        var unitJobBlocks = ExtractJobStepBlocks(lines, "dotnet-test-unit");
        unitJobBlocks.Single(b => b.Contains("name: Run Discovered .NET Unit & Architecture Tests", StringComparison.Ordinal))
            .Should().Contain("bash scripts/run-dotnet-test-tier.sh unit TestResults/gxp-unit");

        unitJobBlocks.Single(b => b.Contains("name: Verify .NET Unit TRX Evidence", StringComparison.Ordinal))
            .Should().Contain("bash scripts/test-check-dotnet-unit-test-results.sh")
            .And.Contain("bash scripts/check-dotnet-unit-test-results.sh TestResults/gxp-unit");

        var postgresShardBlocks = ExtractJobStepBlocks(lines, "dotnet-test-postgres-shard");
        postgresShardBlocks.Single(b => b.Contains("name: Run PostgreSQL Test Shard", StringComparison.Ordinal))
            .Should().Contain("bash scripts/run-postgres-test-shard.sh \"$SHARD\" TestResults/gxp");
        postgresShardBlocks.Single(b => b.Contains("name: Upload .NET PostgreSQL Shard TRX Test Report", StringComparison.Ordinal))
            .Should().Contain("name: trx-report-dotnet-postgres-${{ matrix.shard }}-${{ github.sha }}-${{ github.run_id }}-${{ github.run_attempt }}");
        postgresShardBlocks.Single(b => b.Contains("name: Upload Verified PostgreSQL Shard GxP Evidence", StringComparison.Ordinal))
            .Should().Contain("name: gxp-test-evidence-shard-${{ matrix.shard }}-${{ github.sha }}-${{ github.run_id }}-${{ github.run_attempt }}");

        var postgresFanInJob = Workflow.Single(j => j.Key == "dotnet-test-postgres");
        postgresFanInJob.Needs.Should().Equal("classify", "dotnet-build", "dotnet-test-postgres-shard");
        var postgresJobBlocks = ExtractJobStepBlocks(lines, "dotnet-test-postgres");
        postgresJobBlocks.Single(b => b.Contains("name: Fail the run when a PostgreSQL test did not execute", StringComparison.Ordinal))
            .Should().Contain("bash scripts/test-check-database-test-results.sh")
            .And.Contain("bash scripts/check-database-test-results.sh");

        string root = RepoRoot();
        var unitProjects = Cadence.Compliance.SolutionTestDiscovery.DiscoverUnitGateProjects(root)
            .Select(p => p.RelativeProjectPath)
            .ToList();
        var postgresProjects = Cadence.Compliance.SolutionTestDiscovery.DiscoverDatabaseProjects(root)
            .Select(p => p.RelativeProjectPath)
            .ToList();
        unitProjects.Should().NotIntersectWith(postgresProjects);

        var allShardedProjects = unitProjects.Concat(postgresProjects).OrderBy(p => p, StringComparer.Ordinal).ToList();
        var slnTestProjects = SolutionManifestParser.ReadProjectPathsFromFile(Path.Combine(root, SolutionManifestParser.DefaultSolutionFileName))
            .Where(rel =>
            {
                string full = Path.Combine(root, rel);
                return File.Exists(full) && File.ReadAllText(full).Contains("Microsoft.NET.Test.Sdk", StringComparison.Ordinal);
            })
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        allShardedProjects.Should().Equal(slnTestProjects,
            "the union of dotnet-test-unit and dotnet-test-postgres must execute 100% of runnable xUnit test projects in Cadence.slnx with zero omissions and zero duplicates");
    }

    [Fact]
    public void SetupNodePnpmCache_IsUsedOnlyInJobsThatRunPnpmInstall()
    {
        string setupNodeActionRaw = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "actions", "setup-node-pnpm", "action.yml"));
        setupNodeActionRaw.Should().Contain("if: inputs.install-dependencies == 'true'")
            .And.Contain("cache: \"pnpm\"")
            .And.Contain("if: inputs.install-dependencies != 'true'");

        string workflowsDir = Path.Combine(RepoRoot(), ".github", "workflows");
        var violations = Directory.EnumerateFiles(workflowsDir, "*.yml")
            .OrderBy(p => p, StringComparer.Ordinal)
            .SelectMany(path => FindJobsWithUnpopulatedPnpmCache(Path.GetFileName(path), File.ReadAllLines(path)))
            .ToList();

        violations.Should().BeEmpty(
            "actions/setup-node with 'cache: pnpm' fails its post-job saveCache step with a Path Validation Error whenever pnpm-lock.yaml changes and no step runs 'pnpm install' to create the pnpm store directory");

        string[] driftedWorkflow =
        [
            "jobs:",
            "  security:",
            "    name: Security and Vulnerability Audit",
            "    steps:",
            "      - name: Set up Node.js",
            "        uses: actions/setup-node@949feb2413d6458794dcd2491c4babbbce0c15c1 # v7",
            "        with:",
            "          node-version: \"22\"",
            "          cache: \"pnpm\"",
            "      - name: Run dependency audit",
            "        run: node scripts/run-cli.js check vulnerabilities",
        ];

        FindJobsWithUnpopulatedPnpmCache("ci.yml", driftedWorkflow)
            .Should().Equal("ci.yml:security");

        var parsedSetupNode = ParseWorkflow(
        [
            "jobs:",
            "  install-default:",
            "    steps:",
            "      - name: Set up Node.js and pnpm",
            "        uses: ./.github/actions/setup-node-pnpm",
            "  install-disabled:",
            "    steps:",
            "      - name: Set up Node.js and pnpm",
            "        uses: ./.github/actions/setup-node-pnpm",
            "        with:",
            "          install-dependencies: \"false\"",
        ]);

        parsedSetupNode.Single(j => j.Key == "install-default").Steps.Single().Run.Should().Be("pnpm install --frozen-lockfile");
        parsedSetupNode.Single(j => j.Key == "install-disabled").Steps.Single().Run.Should().BeNull();

        var styleInstall = CiPlan.Jobs.Single(j => j.Key == "static-and-lint")
            .Steps.Single(s => s.Name == "Set up Node.js and pnpm");
        styleInstall.CoveredBy.Should().BeNull();
        styleInstall.Commands.Select(c => c.Display).Should().Equal("pnpm install --frozen-lockfile");

        foreach (string coveredJob in new[] { "docs-build", "unit-tests", "e2e-static-a11y", "e2e-live-stack" })
        {
            var installStep = CiPlan.Jobs.Single(j => j.Key == coveredJob)
                .Steps.Single(s => s.Name == "Set up Node.js and pnpm");
            installStep.CoveredBy.Should().Be("static-and-lint/Set up Node.js and pnpm");
            installStep.Commands.Select(c => c.Display).Should().Equal("pnpm install --frozen-lockfile");
        }

        CiPlan.Jobs.Single(j => j.Key == "repo-quality")
            .Steps.Should().NotContain(s => s.Name == "Set up Node.js and pnpm");
        CiPlan.Jobs.Single(j => j.Key == "security")
            .Steps.Should().NotContain(s => s.Name == "Set up Node.js and pnpm");
        CiPlan.Jobs.Single(j => j.Key == "compliance")
            .Steps.Should().NotContain(s => s.Name == "Set up Node.js and pnpm");

        var staticAndLintSteps = CiPlan.Jobs.Single(j => j.Key == "static-and-lint").Steps.ToList();
        int buildIndex = staticAndLintSteps.FindIndex(s => s.Name == "Build frontend workspace");
        int bundleCheckIndex = staticAndLintSteps.FindIndex(s => s.Name == "Enforce initial JavaScript budget");
        buildIndex.Should().BeGreaterThanOrEqualTo(0);
        bundleCheckIndex.Should().BeGreaterThan(buildIndex);
        staticAndLintSteps[buildIndex].Commands.Select(c => c.Display).Should().Equal("pnpm build");
        staticAndLintSteps[bundleCheckIndex].Commands.Select(c => c.Display).Should().Equal("pnpm frontend:bundle:check");
    }

    [Fact]
    public void ClassifyRouting_EnforcesWorkflowsDotnetFrontendAndContainerMatrixParity()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (string ciPipelinePath in new[]
        {
            ".github/workflows/ci.yml",
            ".github/actions/setup-dotnet/action.yml",
        })
        {
            var ciPipelineResult = RunClassifyScript(ciPipelinePath);
            ciPipelineResult["ci_pipeline"].Should().Be("true", $"'{ciPipelinePath}' must trigger CI_PIPELINE=true");
            ciPipelineResult["workflows"].Should().Be("true", $"'{ciPipelinePath}' must trigger WORKFLOWS=true");
        }

        foreach (string auxiliaryWorkflowPath in new[]
        {
            ".github/CODEOWNERS",
            ".github/dependabot.yml",
            ".github/workflows/codeql.yml",
            ".github/workflows/conflict-check.yml",
            ".github/workflows/cancel-closed-pr-ci.yml",
            ".github/rulesets/main-branch.json",
        })
        {
            var auxiliaryResult = RunClassifyScript(auxiliaryWorkflowPath);
            auxiliaryResult["workflows"].Should().Be("true", $"'{auxiliaryWorkflowPath}' must trigger WORKFLOWS=true");
            auxiliaryResult["ci_pipeline"].Should().Be("false", $"'{auxiliaryWorkflowPath}' is an auxiliary .github path and must keep CI_PIPELINE=false");
        }

        var compose = RunClassifyScript("docker/docker-compose.yml");
        compose["dotnet"].Should().Be("true", "docker/docker-compose.yml must trigger DOTNET=true for PostgresVersionPinTests");

        var schemaDoc = RunClassifyScript("docs/schema/folio.md");
        schemaDoc["dotnet"].Should().Be("true", "docs/schema/* must trigger DOTNET=true for schema-doc");

        foreach (string frontendPath in new[]
        {
            "docs/.vitepress/config.mjs",
            "docs/.vitepress/navigation.test.mjs",
            "scripts/build-docs.js",
            "scripts/generate-parity-views.mjs",
            "scripts/stitch-sync.mjs",
        })
        {
            var frontendResult = RunClassifyScript(frontendPath);
            frontendResult["frontend"].Should().Be("true", $"'{frontendPath}' must trigger FRONTEND=true so unit-tests runs vitest.config.mjs");
        }

        var beaconContracts = RunClassifyScript("products/beacon/Cadence.Beacon.Edge.Contracts/Dto.cs");
        beaconContracts["container_scan"].Should().Be("true");
        ExtractMatrixTargets(beaconContracts["container_matrix"]).Should().Contain("platform-host")
            .And.Contain("beacon-portal");

        var bannedSymbolsHttp = RunClassifyScript("tests/architecture/BannedSymbols.Http.txt");
        bannedSymbolsHttp["container_scan"].Should().Be("true");
        ExtractMatrixTargets(bannedSymbolsHttp["container_matrix"]).Should().Contain(["gateway", "platform-host", "beacon-portal", "kernel-api"]);

        var dotnetTools = RunClassifyScript(".config/dotnet-tools.json");
        dotnetTools["container_scan"].Should().Be("true");
        ExtractMatrixTargets(dotnetTools["container_matrix"]).Should().Contain(["gateway", "platform-host", "beacon-portal", "kernel-api"]);

        foreach (string nonContainerDependencyPath in new[]
        {
            "pnpm-lock.yaml",
            "package.json",
            ".github/workflows/conflict-check.yml",
            ".github/dependabot.yml",
            "docker/docker-compose.yml",
            "docker/docker-compose.tls.yml",
            "docker/cadence-realm.json",
            "docker/nginx/default.conf",
            "packages/cli/src/Services/CiPlan.cs",
        })
        {
            var nonContainerResult = RunClassifyScript(nonContainerDependencyPath);
            nonContainerResult["container_scan"].Should().Be("false", $"'{nonContainerDependencyPath}' does not affect container images and must not trigger container-security");
            nonContainerResult["container_matrix"].Should().BeEmpty();
        }

        foreach (string dotnetContainerDependencyPath in new[]
        {
            "Directory.Packages.props",
            "docker/Dockerfile.dotnet",
            "packages/cli/src/Cadence.Cli.csproj",
            "packages/tooling_core/src/Services/Sample.cs",
        })
        {
            var dotnetContainerResult = RunClassifyScript(dotnetContainerDependencyPath);
            dotnetContainerResult["container_scan"].Should().Be("true", $"'{dotnetContainerDependencyPath}' must trigger container-security for active .NET images");
            ExtractMatrixTargets(dotnetContainerResult["container_matrix"]).Should().BeEquivalentTo("gateway", "platform-host", "beacon-portal", "kernel-api");
        }

        var scePython = RunClassifyScript("docker/sce/python/Dockerfile");
        scePython["container_scan"].Should().Be("true");
        ExtractMatrixTargets(scePython["container_matrix"]).Should().BeEquivalentTo("sce-python");

        var sceR = RunClassifyScript("docker/sce/r/Dockerfile");
        sceR["container_scan"].Should().Be("true");
        ExtractMatrixTargets(sceR["container_matrix"]).Should().BeEquivalentTo("sce-r");

        foreach (string allContainerDependencyPath in new[]
        {
            ".dockerignore",
            ".github/workflows/ci.yml",
        })
        {
            var allContainerResult = RunClassifyScript(allContainerDependencyPath);
            allContainerResult["container_scan"].Should().Be("true", $"'{allContainerDependencyPath}' must trigger container-security for all active images");
            ExtractMatrixTargets(allContainerResult["container_matrix"]).Should().BeEquivalentTo("gateway", "platform-host", "beacon-portal", "kernel-api", "sce-python", "sce-r");
        }
    }

    [Fact]
    public void ContainerScanTriggerGlobs_CoverEveryExplicitFileCopiedInDockerfileDotnet()
    {
        string dockerfilePath = Path.Combine(RepoRoot(), "docker", "Dockerfile.dotnet");
        string[] lines = File.ReadAllLines(dockerfilePath);

        var copiedFiles = new List<string>();
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (!line.StartsWith("COPY ", StringComparison.Ordinal))
            {
                continue;
            }

            var tokens = line["COPY ".Length..]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => !t.StartsWith("--", StringComparison.Ordinal))
                .ToList();
            if (tokens.Count < 2 || line.Contains("--from=", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (string source in tokens.Take(tokens.Count - 1))
            {
                if (source == "." || source.EndsWith('/'))
                {
                    continue;
                }

                copiedFiles.Add(source);
            }
        }

        copiedFiles.Should().NotBeEmpty();
        foreach (string source in copiedFiles)
        {
            CiPlan.IsContainerScanTrigger(source).Should().BeTrue(
                $"every explicit repository file copied in docker/Dockerfile.dotnet ('{source}') must be covered by CiPlan.ContainerScanTriggerGlobs");
        }
    }

    [Fact]
    public void ClassifyFrontendRouting_CoversEveryVitestRootSuiteAndImportedRelativeModule()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = RepoRoot();
        var testFiles = Directory.EnumerateFiles(Path.Combine(root, "scripts", "tests"), "*.test.mjs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", ".vitepress"), "*.test.mjs", SearchOption.AllDirectories)
                .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}.temp{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !p.Contains($"{Path.DirectorySeparatorChar}cache{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !p.Contains($"{Path.DirectorySeparatorChar}dist{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !p.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        testFiles.Should().NotBeEmpty();

        var checkedRelativePaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (string testFile in testFiles)
        {
            string testRelPath = Path.GetRelativePath(root, testFile).Replace('\\', '/');
            checkedRelativePaths.Add(testRelPath);

            string content = File.ReadAllText(testFile);
            string testDir = Path.GetDirectoryName(testFile)!;
            foreach (Match match in RelativeModuleImportOrRequire().Matches(content))
            {
                string specifier = match.Groups[1].Value;
                string resolvedFullPath = Path.GetFullPath(Path.Combine(testDir, specifier));
                File.Exists(resolvedFullPath).Should().BeTrue($"relative import '{specifier}' in '{testRelPath}' must resolve to a file");
                string resolvedRelPath = Path.GetRelativePath(root, resolvedFullPath).Replace('\\', '/');
                checkedRelativePaths.Add(resolvedRelPath);
            }
        }

        foreach (string relPath in checkedRelativePaths.OrderBy(p => p, StringComparer.Ordinal))
        {
            var result = RunClassifyScript(relPath);
            result["frontend"].Should().Be("true",
                $"vitest.config.mjs target '{relPath}' must set frontend=true in ci.yml classify so unit-tests executes and uploads vitest-docs.xml");
        }
    }

    private static Dictionary<string, string> RunClassifyScript(params string[] changedFiles)
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        int classifyIdx = Array.FindIndex(lines, l => l == "  classify:");
        int safeStart = Array.FindIndex(lines, classifyIdx, l => l.Trim() == "SAFE=true");
        int outputEnd = Array.FindIndex(lines, safeStart, l => l.Trim() == "} >> \"$GITHUB_OUTPUT\"");
        classifyIdx.Should().BeGreaterThan(0);
        safeStart.Should().BeGreaterThan(classifyIdx);
        outputEnd.Should().BeGreaterThan(safeStart);

        var scriptLines = lines[safeStart..(outputEnd + 1)]
            .Select(l => l.Length >= 10 ? l[10..] : string.Empty);
        string script = string.Join('\n', scriptLines);

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-classify-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllLines(Path.Combine(tempDir, "changed_files.txt"), changedFiles);
            string outputFile = Path.Combine(tempDir, "github_output.txt");
            File.WriteAllText(outputFile, string.Empty);

            var psi = new ProcessStartInfo("bash")
            {
                WorkingDirectory = tempDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.Environment["GITHUB_OUTPUT"] = outputFile;
            psi.ArgumentList.Add("-eo");
            psi.ArgumentList.Add("pipefail");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);

            using var proc = Process.Start(psi)!;
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            proc.ExitCode.Should().Be(0, $"classify script failed for [{string.Join(", ", changedFiles)}]: {stdout}\n{stderr}");

            var outputs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(outputFile))
            {
                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    outputs[line[..eq]] = line[(eq + 1)..];
                }
            }

            return outputs;
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static List<string> ExtractMatrixTargets(string matrixJson)
    {
        var node = JsonNode.Parse(matrixJson)!.AsObject();
        return [.. node["include"]!.AsArray().Select(item => item!["target"]!.GetValue<string>())];
    }

    [GeneratedRegex(@"(?:from\s+|require\s*\(\s*)[""'](\.\.?/[^""']+)[""']")]
    private static partial Regex RelativeModuleImportOrRequire();

    private static List<string> FindJobsWithUnpopulatedPnpmCache(string workflowFile, string[] lines)
    {
        var violations = new List<string>();
        foreach (var job in ParseWorkflow(lines))
        {
            if (!JobUsesSetupNodePnpmCache(lines, job.Key))
            {
                continue;
            }

            bool installsPackages = job.Steps.Any(
                s => s.Run?.Contains("pnpm install", StringComparison.Ordinal) is true);
            if (!installsPackages)
            {
                violations.Add($"{workflowFile}:{job.Key}");
            }
        }

        return violations;
    }

    private static bool JobUsesSetupNodePnpmCache(string[] lines, string jobKey)
    {
        foreach (string stepBlock in ExtractJobStepBlocks(lines, jobKey))
        {
            if (stepBlock.Contains("actions/setup-node", StringComparison.Ordinal) &&
                SetupNodePnpmCacheLine().IsMatch(stepBlock))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> ExtractJobStepBlocks(string[] lines, string jobKey)
    {
        string jobHeader = $"  {jobKey}:";
        int start = Array.FindIndex(lines, l => l.TrimEnd() == jobHeader);
        if (start < 0)
        {
            return [];
        }

        var blocks = new List<string>();
        var current = new List<string>();
        for (int i = start + 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (TryMatch(line, @"^  ([A-Za-z0-9_-]+):\s*$", out _))
            {
                break;
            }

            if (line.StartsWith("      - ", StringComparison.Ordinal))
            {
                if (current.Count > 0)
                {
                    blocks.Add(string.Join('\n', current));
                    current.Clear();
                }

                current.Add(line);
            }
            else if (current.Count > 0)
            {
                current.Add(line);
            }
        }

        if (current.Count > 0)
        {
            blocks.Add(string.Join('\n', current));
        }

        return blocks;
    }

    [GeneratedRegex(@"(?m)^\s+cache:\s*[""']?pnpm[""']?\s*(?:#.*)?$")]
    private static partial Regex SetupNodePnpmCacheLine();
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

    private sealed record WorkflowStep(string Name, string? If, string? Run, string? Uses = null);

    private sealed record WorkflowJob(string Key, string Name, string? If, IReadOnlyList<string> Needs, List<WorkflowStep> Steps);

    /// <summary>
    /// Reads the parts of a GitHub Actions workflow this test needs (job keys, names, <c>if</c>, single-line or
    /// multiline <c>needs</c>, and each step's name, <c>if</c>, mapped <c>uses</c> and <c>run</c>), relying on the
    /// two-space indentation ci.yml uses.
    /// </summary>
    private static List<WorkflowJob> ParseWorkflow(string[] lines)
    {
        var jobs = new List<WorkflowJob>();
        bool inJobs = false;
        string? key = null, name = null, jobIf = null;
        IReadOnlyList<string> needs = [];
        List<WorkflowStep> steps = [];
        string? stepName = null, stepIf = null, stepRun = null, stepUses = null;
        bool inStep = false;
        bool inStepWith = false;
        bool setupNodeInstallsDependencies = true;

        void FlushStep()
        {
            if (inStep && stepName is not null)
            {
                string? effectiveRun = stepRun;
                if (effectiveRun is null && stepUses == "./.github/actions/setup-node-pnpm" && setupNodeInstallsDependencies)
                {
                    effectiveRun = "pnpm install --frozen-lockfile";
                }

                steps.Add(new WorkflowStep(stepName, stepIf, effectiveRun, stepUses));
            }

            inStep = false;
            inStepWith = false;
            setupNodeInstallsDependencies = true;
            stepName = stepIf = stepRun = stepUses = null;
        }

        void FlushJob()
        {
            FlushStep();
            if (key is not null) jobs.Add(new WorkflowJob(key, name ?? key, jobIf, needs, steps));
            _ = name = jobIf = null;
            needs = [];
            steps = [];
        }

        int i = 0;
        while (i < lines.Length)
        {
            string line = lines[i++];
            if (line == "jobs:")
            {
                inJobs = true;
            }
            else if (!inJobs)
            {
                // The triggers and permissions above 'jobs:' are not needed.
            }
            else if (TryMatch(line, @"^  ([A-Za-z0-9_-]+):\s*$", out var jobKey))
            {
                FlushJob();
                key = jobKey;
            }
            else if (key is null)
            {
                // Nothing before the first job key.
            }
            else if (!inStep && TryMatch(line, @"^    name: (.+)$", out var jobName))
            {
                name = Unquote(jobName);
            }
            else if (!inStep && TryMatch(line, @"^    if: (.+)$", out var condition))
            {
                jobIf = ParseScalarOrFolded(condition, lines, ref i, "      ");
            }
            else if (!inStep && TryMatch(line, @"^    needs:\s*(.*)$", out var rawNeeds))
            {
                needs = ParseNeeds(rawNeeds, lines, ref i);
            }
            else if (TryMatch(line, @"^      - (.*)$", out var firstKey))
            {
                FlushStep();
                inStep = true;
                if (TryMatch(firstKey, @"^name: (.+)$", out var dashName))
                {
                    stepName = Unquote(dashName);
                }
                else if (TryMatch(firstKey, @"^uses:\s*([^\s@#]+)", out var dashAction))
                {
                    stepUses = dashAction;
                    if (UsesCommands.TryGetValue(dashAction, out var mappedRun)) stepRun = mappedRun;
                }
            }
            else if (!inStep)
            {
                // Job settings other than name, if and needs.
            }
            else if (TryMatch(line, @"^        name: (.+)$", out var nestedName))
            {
                inStepWith = false;
                stepName = Unquote(nestedName);
            }
            else if (TryMatch(line, @"^        if: (.+)$", out var stepCondition))
            {
                inStepWith = false;
                stepIf = stepCondition;
            }
            else if (TryMatch(line, @"^        uses:\s*([^\s@#]+)", out var action))
            {
                inStepWith = false;
                stepUses = action;
                if (UsesCommands.TryGetValue(action, out var mappedRun)) stepRun = mappedRun;
            }
            else if (TryMatch(line, @"^        with:\s*$", out _))
            {
                inStepWith = true;
            }
            else if (inStepWith && TryMatch(line, @"^          install-dependencies:\s*(.+)$", out var installDependencies))
            {
                if (string.Equals(Unquote(StripInlineComment(installDependencies)), "false", StringComparison.OrdinalIgnoreCase))
                {
                    setupNodeInstallsDependencies = false;
                }
            }
            else if (TryMatch(line, @"^        run: (.*)$", out var run))
            {
                inStepWith = false;
                if (!run.StartsWith('|'))
                {
                    stepRun = run;
                    continue;
                }

                // A block scalar: every following line that is blank or indented further than 'run:'.
                var block = new List<string>();
                while (i < lines.Length && (lines[i].Trim().Length == 0 || lines[i].StartsWith("          ", StringComparison.Ordinal)))
                {
                    block.Add(lines[i].Trim());
                    i++;
                }

                stepRun = string.Join('\n', block);
            }
            else if (TryMatch(line, @"^        [A-Za-z0-9_-]+:", out _))
            {
                inStepWith = false;
            }
        }

        FlushJob();
        return jobs;
    }

    private static string ParseScalarOrFolded(string head, string[] lines, ref int index, string indent)
    {
        string trimmed = head.Trim();
        if (trimmed is not ">-" and not ">" and not "|" and not "|-")
        {
            return head;
        }

        var parts = new List<string>();
        while (index < lines.Length && (lines[index].Trim().Length == 0 || lines[index].StartsWith(indent, StringComparison.Ordinal)))
        {
            string part = lines[index++].Trim();
            if (part.Length > 0) parts.Add(part);
        }

        return string.Join(' ', parts);
    }

    private static IReadOnlyList<string> ParseNeeds(string rawNeeds, string[] lines, ref int index)
    {
        string value = StripInlineComment(rawNeeds).Trim();
        if (value.Length == 0 && index < lines.Length && lines[index].TrimStart().StartsWith('['))
        {
            value = StripInlineComment(lines[index++]).Trim();
        }

        if (value.StartsWith('['))
        {
            var buffer = new List<string> { value };
            while (!value.Contains(']') && index < lines.Length)
            {
                value = StripInlineComment(lines[index++]).Trim();
                buffer.Add(value);
            }

            string joined = string.Join(' ', buffer);
            int open = joined.IndexOf('[');
            int close = joined.LastIndexOf(']');
            string inner = open >= 0 && close > open ? joined[(open + 1)..close] : joined.Trim('[', ']');
            return [.. inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Unquote)];
        }

        if (value.Length == 0)
        {
            var items = new List<string>();
            while (index < lines.Length && TryMatch(lines[index], @"^      -\s*(.+)$", out var item))
            {
                items.Add(Unquote(StripInlineComment(item)));
                index++;
            }

            return items;
        }

        return [Unquote(value)];
    }

    private static string StripInlineComment(string line)
    {
        int hash = line.IndexOf('#');
        return hash >= 0 ? line[..hash] : line;
    }

    private static bool TryMatch(string input, string pattern, out string group)
    {
        var match = Regex.Match(input, pattern);
        group = match.Success ? match.Groups[1].Value : "";
        return match.Success;
    }

    private static string Unquote(string value) => value.Trim().Trim('"', '\'');
}
