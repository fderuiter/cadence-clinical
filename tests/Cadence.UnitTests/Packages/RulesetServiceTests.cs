using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public sealed class RulesetServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"ruleset-service-tests-{Guid.NewGuid():N}");

    public RulesetServiceTests()
    {
        Directory.CreateDirectory(_root);
        SeedValidFixture();
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        foreach (var file in new DirectoryInfo(_root).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.Attributes = FileAttributes.Normal;
        }

        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Validate_OnRepositoryRoot_Passes()
    {
        string repoRoot = FindRepositoryRoot();
        using var writer = new StringWriter();

        int exitCode = RulesetService.Validate(repoRoot, writer);

        exitCode.Should().Be(0, writer.ToString());
        writer.ToString().Should().Contain("Validated 4 declarative rulesets");

        foreach (string branchFile in new[] { "main.json", "release_branches.json" })
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(repoRoot, ".github", "rulesets", branchFile)));
            var bypassActors = doc.RootElement.GetProperty("bypass_actors");
            bypassActors.GetArrayLength().Should().BeGreaterThan(0);
            foreach (var actor in bypassActors.EnumerateArray())
            {
                actor.GetProperty("actor_id").GetInt64().Should().Be(RulesetService.RepositoryAdminRoleId);
                actor.GetProperty("actor_type").GetString().Should().Be("RepositoryRole");
                actor.GetProperty("bypass_mode").GetString().Should().Be("pull_request");
            }
        }

        using var tagDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(repoRoot, ".github", "rulesets", "version_tags.json")));
        tagDoc.RootElement.GetProperty("bypass_actors").GetArrayLength().Should().Be(0);
        tagDoc.RootElement.GetProperty("rules").EnumerateArray()
            .Select(r => r.GetProperty("type").GetString())
            .Should().BeEquivalentTo("required_signatures", "deletion", "non_fast_forward");

        using var tagCreationDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(repoRoot, ".github", "rulesets", "version_tags_creation.json")));
        var tagCreationBypassActors = tagCreationDoc.RootElement.GetProperty("bypass_actors");
        tagCreationBypassActors.GetArrayLength().Should().BeGreaterThan(0);
        foreach (var actor in tagCreationBypassActors.EnumerateArray())
        {
            actor.GetProperty("actor_id").GetInt64().Should().Be(RulesetService.RepositoryAdminRoleId);
            actor.GetProperty("actor_type").GetString().Should().Be("RepositoryRole");
            actor.GetProperty("bypass_mode").GetString().Should().Be("always");
        }

        tagCreationDoc.RootElement.GetProperty("rules").EnumerateArray()
            .Select(r => r.GetProperty("type").GetString())
            .Should().Equal("creation");
    }

    [Fact]
    public void Validate_OnValidFixture_Passes()
    {
        using var writer = new StringWriter();

        int exitCode = RulesetService.Validate(_root, writer);

        exitCode.Should().Be(0, writer.ToString());
        writer.ToString().Should().Contain("Validated 4 declarative rulesets");
    }

    [Fact]
    public void Validate_FailsWhenStrictStatusChecksPolicyIsDisabled()
    {
        WriteMainRuleset(strict: false, integrationId: RulesetService.GitHubActionsIntegrationId, firstCheck: "CI Gate");
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain("strict_required_status_checks_policy");
    }

    [Fact]
    public void Validate_FailsWhenStatusCheckIntegrationIdIsMissingOrWrong()
    {
        WriteMainRuleset(strict: true, integrationId: 99999, firstCheck: "CI Gate");
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain("integration_id");
    }

    [Fact]
    public void Validate_FailsWhenRulesetReferencesRemovedOrConditionalCheck()
    {
        WriteMainRuleset(strict: true, integrationId: RulesetService.GitHubActionsIntegrationId, firstCheck: "Frontend & Backend Unit Tests");
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain("Frontend & Backend Unit Tests");
    }

    [Fact]
    public void Validate_FailsWhenPushOnlyOrAutomergeJobIsRequiredInRuleset()
    {
        Write(".github/rulesets/main.json", """
            {
              "name": "main-branch-protection",
              "target": "branch",
              "enforcement": "active",
              "conditions": { "ref_name": { "include": ["refs/heads/main"], "exclude": [] } },
              "rules": [
                { "type": "deletion" },
                { "type": "non_fast_forward" },
                { "type": "pull_request", "parameters": { "required_approving_review_count": 1, "require_code_owner_review": true } },
                {
                  "type": "required_status_checks",
                  "parameters": {
                    "strict_required_status_checks_policy": true,
                    "required_status_checks": [
                      { "context": "CI Gate", "integration_id": 15368 },
                      { "context": "Check for Merge Conflicts", "integration_id": 15368 },
                      { "context": "Enable Automerge", "integration_id": 15368 },
                      { "context": "Parallel E2E Accessibility Testing", "integration_id": 15368 }
                    ]
                  }
                }
              ]
            }
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        string output = writer.ToString();
        output.Should().Contain("Enable Automerge");
        output.Should().Contain("Parallel E2E Accessibility Testing");
    }

    [Fact]
    public void Validate_FailsWhenCiGateOmitsValidationJobOrLacksIfAlways()
    {
        WriteCiWorkflow(ciGateNeeds: "[unit-tests]", ciGateIf: "success()", checkComplianceResult: false);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        string output = writer.ToString();
        output.Should().Contain("if: always()");
        output.Should().Contain("compliance");
    }

    [Fact]
    public void Validate_FailsWhenCiGateAllowsRequiredComplianceJobToSkip()
    {
        Write(".github/workflows/ci.yml", """
            name: CI
            on:
              push:
                branches: [main]
              pull_request:
                branches: [main]
            jobs:
              unit-tests:
                name: Frontend Unit Tests
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
              compliance:
                name: GxP Compliance & Qualification Reporting
                needs: [unit-tests]
                if: always() && needs.unit-tests.result == 'success'
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
              ci-gate:
                name: CI Gate
                needs: [unit-tests, compliance]
                if: always()
                runs-on: ubuntu-latest
                steps:
                  - name: Verify validation job outcomes
                    env:
                      UNIT_RESULT: ${{ needs.unit-tests.result }}
                      COMPLIANCE_RESULT: ${{ needs.compliance.result }}
                    run: |
                      if [ "$UNIT_RESULT" != "success" ]; then exit 1; fi
                      if [ "$COMPLIANCE_RESULT" != "success" ] && [ "$COMPLIANCE_RESULT" != "skipped" ]; then exit 1; fi
              classify:
                name: Classify Change
                if: github.event_name == 'pull_request'
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain("must fail when required job 'compliance' is skipped");
    }

    [Theory]
    [InlineData(
        "always() && !cancelled() && (github.event_name == 'push' || (github.event_name == 'merge_group' && needs.classify.outputs.container_scan == 'true') || (github.event_name == 'pull_request' && needs.classify.outputs.container_scan == 'true'))",
        "github.event_name == 'pull_request'",
        true,
        "job 'classify' must run on both 'pull_request' and 'merge_group' events")]
    [InlineData(
        "always() && !cancelled() && (github.event_name == 'push' || github.event_name == 'merge_group' || (github.event_name == 'pull_request' && needs.classify.outputs.container_scan == 'true'))",
        "github.event_name == 'pull_request' || github.event_name == 'merge_group'",
        true,
        "job 'container-security' must trigger on 'merge_group' only when 'needs.classify.outputs.*' is 'true'")]
    [InlineData(
        "always() && !cancelled() && (github.event_name == 'push' || (github.event_name == 'pull_request' && needs.classify.outputs.container_scan == 'true'))",
        "github.event_name == 'pull_request' || github.event_name == 'merge_group'",
        true,
        "job 'container-security' must trigger on 'merge_group' only when 'needs.classify.outputs.*' is 'true'")]
    [InlineData(
        "always() && !cancelled() && ((github.event_name == 'merge_group' && needs.classify.outputs.container_scan == 'true') || (github.event_name == 'pull_request' && needs.classify.outputs.container_scan == 'true'))",
        "github.event_name == 'pull_request' || github.event_name == 'merge_group'",
        true,
        "job 'container-security' must keep 'push' runs unconditional")]
    [InlineData(
        "always() && !cancelled() && (github.event_name == 'push' || (github.event_name == 'workflow_dispatch' && github.ref == 'refs/heads/main') || (github.event_name == 'merge_group' && needs.classify.outputs.container_scan == 'true') || (github.event_name == 'pull_request' && needs.classify.outputs.container_scan == 'true'))",
        "github.event_name == 'pull_request' || github.event_name == 'merge_group'",
        true,
        "job 'container-security' must keep protected 'workflow_dispatch' refs")]
    [InlineData(
        "always() && !cancelled() && (github.event_name == 'push' || (github.event_name == 'merge_group' && needs.classify.outputs.container_scan == 'true') || (github.event_name == 'pull_request' && needs.classify.outputs.container_scan == 'true'))",
        "github.event_name == 'pull_request' || github.event_name == 'merge_group'",
        false,
        "must allow 'skipped' for conditional job 'container-security' on both 'pull_request' and 'merge_group'")]
    public void Validate_FailsWhenMergeGroupContainerSecurityOrCiGateParityDrifts(
        string containerSecurityIf,
        string classifyIf,
        bool includeMergeGroupInCiGate,
        string expectedError)
    {
        string containerGateBlock = includeMergeGroupInCiGate
            ? DefaultContainerGateBlock
            : """
                        if [ "$EVENT_NAME" = "pull_request" ]; then
                          if [ "$CONTAINER_RESULT" != "success" ] && [ "$CONTAINER_RESULT" != "skipped" ]; then exit 1; fi
                        elif [ "$CONTAINER_RESULT" != "success" ]; then
                          exit 1
                        fi
              """;
        WriteCiWorkflow(
            ciGateNeeds: "[unit-tests, container-security, compliance]",
            ciGateIf: "always()",
            checkComplianceResult: true,
            containerSecurityIf: containerSecurityIf,
            classifyIf: classifyIf,
            containerGateBlock: containerGateBlock);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain(expectedError);
    }

    [Fact]
    public void Validate_FailsWhenCiGateAllowsContainerSecuritySkipOnPushOrWorkflowDispatch()
    {
        const string unguardedSkipBlock = """
                      if [ "$CONTAINER_RESULT" != "success" ] && [ "$CONTAINER_RESULT" != "skipped" ]; then exit 1; fi
            """;
        WriteCiWorkflow(
            ciGateNeeds: "[unit-tests, container-security, compliance]",
            ciGateIf: "always()",
            checkComplianceResult: true,
            containerGateBlock: unguardedSkipBlock);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain("while failing skipped 'push'/'workflow_dispatch' runs");
    }

    [Theory]
    [InlineData("pull_request", "refs/pull/42/merge", "success", 0)]
    [InlineData("pull_request", "refs/pull/42/merge", "skipped", 0)]
    [InlineData("pull_request", "refs/pull/42/merge", "failure", 1)]
    [InlineData("pull_request", "refs/pull/42/merge", "cancelled", 1)]
    [InlineData("merge_group", "refs/gh-readonly-queue/main/pr-42", "success", 0)]
    [InlineData("merge_group", "refs/gh-readonly-queue/main/pr-42", "skipped", 0)]
    [InlineData("merge_group", "refs/gh-readonly-queue/main/pr-42", "failure", 1)]
    [InlineData("merge_group", "refs/gh-readonly-queue/main/pr-42", "cancelled", 1)]
    [InlineData("push", "refs/heads/main", "success", 0)]
    [InlineData("push", "refs/heads/main", "skipped", 1)]
    [InlineData("push", "refs/heads/main", "failure", 1)]
    [InlineData("push", "refs/heads/main", "cancelled", 1)]
    [InlineData("workflow_dispatch", "refs/heads/main", "success", 0)]
    [InlineData("workflow_dispatch", "refs/heads/release/1.0", "success", 0)]
    [InlineData("workflow_dispatch", "refs/tags/v1.0.0", "success", 0)]
    [InlineData("workflow_dispatch", "refs/heads/main", "skipped", 1)]
    [InlineData("workflow_dispatch", "refs/heads/main", "failure", 1)]
    [InlineData("workflow_dispatch", "refs/heads/main", "cancelled", 1)]
    [InlineData("workflow_dispatch", "refs/heads/feature/unprotected", "success", 1)]
    public void CiWorkflowCiGate_EnforcesContainerSecurityParityAcrossEvents(
        string eventName,
        string refName,
        string containerSecurityResult,
        int expectedExitCode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string ciPath = Path.Combine(FindRepositoryRoot(), ".github", "workflows", "ci.yml");
        string[] lines = File.ReadAllLines(ciPath);
        string raw = string.Join('\n', lines);

        raw.Should().Contain("(github.event_name == 'merge_group' && needs.classify.outputs.container_scan == 'true')")
            .And.Contain("(github.event_name == 'pull_request' && needs.classify.outputs.container_scan == 'true')")
            .And.Contain("github.event_name == 'push'")
            .And.Contain("github.event_name == 'workflow_dispatch'")
            .And.NotContain("dependabot[bot]")
            .And.NotContain("contains(github.event.pull_request.labels.*.name, 'dependencies')")
            .And.NotContain("PR_DEPENDENCY_FORCE");

        string ciGateScript = ExtractCiGateScript(lines);
        var psi = new ProcessStartInfo("bash")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        string summaryFile = Path.Combine(_root, $"summary-{Guid.NewGuid():N}.md");
        psi.Environment["GITHUB_STEP_SUMMARY"] = summaryFile;
        psi.Environment["EVENT_NAME"] = eventName;
        psi.Environment["REF_NAME"] = refName;
        psi.Environment["CLASSIFY_RESULT"] = eventName is "pull_request" or "merge_group" ? "success" : "skipped";
        psi.Environment["CLASSIFY_DOTNET"] = "false";
        psi.Environment["CLASSIFY_FRONTEND"] = "false";
        psi.Environment["CLASSIFY_DOCS"] = "false";
        psi.Environment["CLASSIFY_CI_PIPELINE"] = "false";
        psi.Environment["CLASSIFY_WORKFLOWS"] = "false";
        psi.Environment["CLASSIFY_CONTAINER_SCAN"] = "false";
        psi.Environment["CONTAINER_SECURITY_RESULT"] = containerSecurityResult;
        foreach (string requiredResultVar in RequiredCiGateEnvVars)
        {
            psi.Environment[requiredResultVar] = "success";
        }

        psi.ArgumentList.Add("-eo");
        psi.ArgumentList.Add("pipefail");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(ciGateScript);

        using var proc = Process.Start(psi)!;
        string stderr = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        proc.ExitCode.Should().Be(
            expectedExitCode,
            $"ci-gate outcome mismatch for event={eventName}, ref={refName}, container-security={containerSecurityResult}: {stdout}\n{stderr}");
        if (refName != "refs/heads/feature/unprotected")
        {
            File.Exists(summaryFile).Should().BeTrue();
            string summaryText = File.ReadAllText(summaryFile);
            summaryText.Should().Contain("## CI Gate Summary")
                .And.Contain($"**Event:** `{eventName}`")
                .And.Contain("| `static-and-lint` |");
        }
    }

    [Theory]
    [InlineData("pull_request", "success", "false", "false", "false", "false", "false", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", 0)]
    [InlineData("merge_group", "success", "false", "false", "false", "false", "false", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", 0)]
    [InlineData("pull_request", "success", "false", "false", "true", "false", "false", "skipped", "skipped", "skipped", "skipped", "skipped", "success", "success", "skipped", "success", 0)]
    [InlineData("pull_request", "success", "false", "false", "true", "false", "false", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", 1)]
    [InlineData("pull_request", "success", "false", "true", "false", "false", "false", "success", "skipped", "skipped", "skipped", "success", "success", "success", "success", "success", 0)]
    [InlineData("pull_request", "success", "false", "true", "false", "false", "false", "skipped", "skipped", "skipped", "skipped", "success", "success", "success", "success", "success", 1)]
    [InlineData("pull_request", "success", "false", "true", "false", "false", "false", "success", "skipped", "skipped", "skipped", "skipped", "success", "success", "success", "success", 1)]
    [InlineData("pull_request", "success", "true", "false", "false", "false", "false", "success", "success", "success", "success", "skipped", "skipped", "skipped", "success", "success", 0)]
    [InlineData("pull_request", "success", "true", "false", "false", "false", "false", "success", "success", "skipped", "success", "skipped", "skipped", "skipped", "success", "success", 1)]
    [InlineData("pull_request", "success", "true", "false", "false", "false", "false", "success", "success", "success", "skipped", "skipped", "skipped", "skipped", "success", "success", 1)]
    [InlineData("pull_request", "success", "false", "false", "false", "false", "true", "success", "success", "success", "skipped", "skipped", "skipped", "skipped", "skipped", "success", 0)]
    [InlineData("pull_request", "success", "false", "false", "false", "false", "true", "success", "success", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "success", 1)]
    [InlineData("pull_request", "success", "false", "false", "false", "false", "true", "success", "success", "success", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", 1)]
    [InlineData("pull_request", "success", "false", "false", "false", "true", "true", "success", "success", "success", "success", "success", "success", "success", "success", "success", 0)]
    [InlineData("pull_request", "success", "false", "false", "false", "true", "true", "success", "success", "success", "skipped", "success", "success", "success", "success", "success", 1)]
    [InlineData("pull_request", "success", "false", "false", "false", "true", "true", "success", "success", "success", "success", "success", "success", "success", "skipped", "success", 1)]
    [InlineData("pull_request", "failure", "false", "false", "false", "false", "false", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", 1)]
    [InlineData("push", "skipped", "false", "false", "false", "false", "false", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", "skipped", 1)]
    public void CiWorkflowCiGate_EnforcesDomainPathFilteringParityAcrossEvents(
        string eventName,
        string classifyResult,
        string dotnet,
        string frontend,
        string docs,
        string ciPipeline,
        string workflows,
        string dotnetBuildResult,
        string dotnetQualityResult,
        string dotnetTestUnitResult,
        string dotnetTestPostgresResult,
        string unitTestsResult,
        string docsBuildResult,
        string e2eStaticResult,
        string e2eLiveResult,
        string complianceResult,
        int expectedExitCode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string ciPath = Path.Combine(FindRepositoryRoot(), ".github", "workflows", "ci.yml");
        string ciGateScript = ExtractCiGateScript(File.ReadAllLines(ciPath));
        var psi = new ProcessStartInfo("bash")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["EVENT_NAME"] = eventName;
        psi.Environment["REF_NAME"] = eventName == "push" ? "refs/heads/main" : "refs/pull/42/merge";
        psi.Environment["CLASSIFY_RESULT"] = classifyResult;
        psi.Environment["CLASSIFY_DOTNET"] = dotnet;
        psi.Environment["CLASSIFY_FRONTEND"] = frontend;
        psi.Environment["CLASSIFY_DOCS"] = docs;
        psi.Environment["CLASSIFY_CI_PIPELINE"] = ciPipeline;
        psi.Environment["CLASSIFY_WORKFLOWS"] = workflows;
        psi.Environment["CLASSIFY_CONTAINER_SCAN"] = "false";
        psi.Environment["STATIC_AND_LINT_RESULT"] = "success";
        psi.Environment["REPO_QUALITY_RESULT"] = "success";
        psi.Environment["NATIVE_AOT_BUILD_RESULT"] = "success";
        psi.Environment["SECURITY_RESULT"] = "success";
        psi.Environment["DOTNET_BUILD_RESULT"] = dotnetBuildResult;
        psi.Environment["DOTNET_QUALITY_RESULT"] = dotnetQualityResult;
        psi.Environment["DOTNET_TEST_UNIT_RESULT"] = dotnetTestUnitResult;
        psi.Environment["DOTNET_TEST_POSTGRES_SHARD_RESULT"] = dotnetTestPostgresResult;
        psi.Environment["DOTNET_TEST_POSTGRES_RESULT"] = dotnetTestPostgresResult;
        psi.Environment["UNIT_TESTS_RESULT"] = unitTestsResult;
        psi.Environment["DOCS_BUILD_RESULT"] = docsBuildResult;
        psi.Environment["E2E_STATIC_A11Y_RESULT"] = e2eStaticResult;
        psi.Environment["E2E_LIVE_STACK_RESULT"] = e2eLiveResult;
        psi.Environment["COMPLIANCE_RESULT"] = complianceResult;
        psi.Environment["CONTAINER_SECURITY_PREFLIGHT_RESULT"] = eventName == "push" ? "success" : "skipped";
        psi.Environment["CONTAINER_SECURITY_RESULT"] = eventName == "push" ? "success" : "skipped";

        psi.ArgumentList.Add("-eo");
        psi.ArgumentList.Add("pipefail");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(ciGateScript);

        using var proc = Process.Start(psi)!;
        string stderr = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        proc.ExitCode.Should().Be(
            expectedExitCode,
            $"ci-gate domain parity mismatch for event={eventName}, classify={classifyResult}, dotnet={dotnet}, frontend={frontend}, docs={docs}, ci_pipeline={ciPipeline}, workflows={workflows}: {stdout}\n{stderr}");
    }

    [Fact]
    public void Validate_PassesWhenConflictCheckRunsUnconditionallyOnEditedEvents()
    {
        Write(".github/workflows/conflict-check.yml", """
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened, edited]
              merge_group:
                branches: [main, release/*]
            concurrency:
              group: ${{ github.workflow }}-${{ github.event.pull_request && github.event.pull_request.number || github.ref }}
              cancel-in-progress: ${{ github.event_name == 'pull_request' && (github.event.action != 'edited' || github.event.changes.base != null) }}
            jobs:
              conflict-check:
                name: Check for Merge Conflicts
                runs-on: ubuntu-slim
                steps:
                  - run: |
                      set -euo pipefail
                      git fetch --no-tags origin "+refs/heads/$BASE_REF:refs/remotes/origin/$BASE_REF" "+refs/pull/$PR_NUMBER/head:refs/remotes/origin/pr/$PR_NUMBER"
                      if ! git merge-tree --write-tree "refs/remotes/origin/$BASE_REF" "refs/remotes/origin/pr/$PR_NUMBER"; then
                        exit 1
                      fi
            """);
        using var writer = new StringWriter();

        int exitCode = RulesetService.Validate(_root, writer);

        exitCode.Should().Be(0, writer.ToString());
        writer.ToString().Should().Contain("Validated 4 declarative rulesets");
    }

    [Fact]
    public void Validate_FailsWhenConflictCheckDefinesSkippingJobIfGuard()
    {
        Write(".github/workflows/conflict-check.yml", """
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened, edited]
              merge_group:
                branches: [main, release/*]
            jobs:
              conflict-check:
                name: Check for Merge Conflicts
                if: github.event_name != 'pull_request' || github.event.action != 'edited' || github.event.changes.base != null
                runs-on: ubuntu-slim
                steps:
                  - run: |
                      set -euo pipefail
                      git fetch --no-tags origin "+refs/heads/$BASE_REF:refs/remotes/origin/$BASE_REF" "+refs/pull/$PR_NUMBER/head:refs/remotes/origin/pr/$PR_NUMBER"
                      if ! git merge-tree --write-tree "refs/remotes/origin/$BASE_REF" "refs/remotes/origin/pr/$PR_NUMBER"; then
                        exit 1
                      fi
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        string output = writer.ToString();
        output.Should().Contain("if:");
        output.Should().Contain("skipped");
    }

    [Fact]
    public void Validate_FailsWhenConflictCheckOmitsEditedTrigger()
    {
        Write(".github/workflows/conflict-check.yml", """
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened]
              merge_group:
                branches: [main, release/*]
            jobs:
              conflict-check:
                name: Check for Merge Conflicts
                runs-on: ubuntu-latest
                steps:
                  - run: |
                      set -euo pipefail
                      git fetch --no-tags origin "+refs/heads/$BASE_REF:refs/remotes/origin/$BASE_REF" "+refs/pull/$PR_NUMBER/head:refs/remotes/origin/pr/$PR_NUMBER"
                      if ! git merge-tree --write-tree "refs/remotes/origin/$BASE_REF" "refs/remotes/origin/pr/$PR_NUMBER"; then
                        exit 1
                      fi
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain("edited");

        // Bare pull_request without explicit types also omits 'edited' in GitHub Actions
        Write(".github/workflows/conflict-check.yml", """
            name: Conflict Check
            on:
              pull_request:
              merge_group:
                branches: [main, release/*]
            jobs:
              conflict-check:
                name: Check for Merge Conflicts
                runs-on: ubuntu-latest
                steps:
                  - run: |
                      set -euo pipefail
                      git fetch --no-tags origin "+refs/heads/$BASE_REF:refs/remotes/origin/$BASE_REF" "+refs/pull/$PR_NUMBER/head:refs/remotes/origin/pr/$PR_NUMBER"
                      if ! git merge-tree --write-tree "refs/remotes/origin/$BASE_REF" "refs/remotes/origin/pr/$PR_NUMBER"; then
                        exit 1
                      fi
            """);
        using var bareWriter = new StringWriter();

        RulesetService.Validate(_root, bareWriter).Should().Be(1);
        bareWriter.ToString().Should().Contain("edited");
    }

    [Fact]
    public void Validate_FailsWhenConflictCheckPollsGhPrViewOrOmitsMergeTree()
    {
        Write(".github/workflows/conflict-check.yml", """
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened, edited]
              merge_group:
                branches: [main, release/*]
            jobs:
              conflict-check:
                name: Check for Merge Conflicts
                runs-on: ubuntu-latest
                steps:
                  - run: |
                      STATUS=$(gh pr view "$PR_NUMBER" --json mergeable --jq .mergeable 2>/dev/null || echo "UNKNOWN")
                      if [ "$STATUS" = "CONFLICTING" ]; then exit 1; fi
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        string output = writer.ToString();
        output.Should().Contain("git merge-tree --write-tree");
        output.Should().Contain("UNKNOWN");
    }

    [Fact]
    public void Validate_FailsWhenWorkflowDefinesAutomergeOrGhPrMerge()
    {
        Write(".github/workflows/automerge-extra.yml", """
            name: Extra Automerge
            on:
              pull_request:
            jobs:
              automerge:
                name: Enable Automerge
                runs-on: ubuntu-latest
                steps:
                  - env:
                      GH_TOKEN: ${{ secrets.GITHUB_TOKEN }}
                    run: gh pr merge "$PR_NUMBER" --auto --squash
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        string output = writer.ToString();
        output.Should().Contain("automerge");
        output.Should().Contain("gh pr merge");
    }

    [Theory]
    [InlineData("""[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "always" }]""", "bypass_actors")]
    [InlineData("""[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "pull_request" }]""", "bypass_actors")]
    [InlineData("""[{ "actor_id": 2, "actor_type": "Team", "bypass_mode": "always" }]""", "bypass_actors")]
    public void Validate_FailsWhenVersionTagsImmutabilityRulesetConfiguresAnyBypassActors(string bypassActorsJson, string expectedError)
    {
        Write(".github/rulesets/version_tags.json", $$"""
            {
              "name": "version-tags-protection",
              "target": "tag",
              "enforcement": "active",
              "bypass_actors": {{bypassActorsJson}},
              "conditions": { "ref_name": { "include": ["refs/tags/v*", "refs/tags/qualification-v*"], "exclude": [] } },
              "rules": [
                { "type": "required_signatures" },
                { "type": "deletion" },
                { "type": "non_fast_forward" }
              ]
            }
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain(expectedError);
    }

    [Theory]
    [InlineData("""[{ "type": "creation" }, { "type": "required_signatures" }, { "type": "deletion" }, { "type": "non_fast_forward" }]""", "must not include 'creation'")]
    [InlineData("""[{ "type": "deletion" }, { "type": "non_fast_forward" }]""", "required_signatures")]
    [InlineData("""[{ "type": "required_signatures" }, { "type": "non_fast_forward" }]""", "deletion")]
    [InlineData("""[{ "type": "required_signatures" }, { "type": "deletion" }]""", "non_fast_forward")]
    public void Validate_FailsWhenVersionTagsImmutabilityRulesetHasInvalidRules(string rulesJson, string expectedError)
    {
        Write(".github/rulesets/version_tags.json", $$"""
            {
              "name": "version-tags-protection",
              "target": "tag",
              "enforcement": "active",
              "bypass_actors": [],
              "conditions": { "ref_name": { "include": ["refs/tags/v*", "refs/tags/qualification-v*"], "exclude": [] } },
              "rules": {{rulesJson}}
            }
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain(expectedError);
    }

    [Theory]
    [InlineData("[]", "bypass_actors")]
    [InlineData("""[{ "actor_id": 2, "actor_type": "RepositoryRole", "bypass_mode": "always" }]""", "actor_id 5")]
    [InlineData("""[{ "actor_id": 5, "actor_type": "Team", "bypass_mode": "always" }]""", "RepositoryRole")]
    [InlineData("""[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "pull_request" }]""", "bypass_mode 'always'")]
    public void Validate_FailsWhenVersionTagsCreationRulesetMisconfiguresReleaseAdminBypassActors(string bypassActorsJson, string expectedError)
    {
        Write(".github/rulesets/version_tags_creation.json", $$"""
            {
              "name": "version-tags-creation-gate",
              "target": "tag",
              "enforcement": "active",
              "bypass_actors": {{bypassActorsJson}},
              "conditions": { "ref_name": { "include": ["refs/tags/v*", "refs/tags/qualification-v*"], "exclude": [] } },
              "rules": [
                { "type": "creation" }
              ]
            }
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain(expectedError);
    }

    [Theory]
    [InlineData("[]", "must include the 'creation' rule")]
    [InlineData("""[{ "type": "creation" }, { "type": "required_signatures" }]""", "required_signatures")]
    [InlineData("""[{ "type": "creation" }, { "type": "deletion" }]""", "deletion")]
    [InlineData("""[{ "type": "creation" }, { "type": "non_fast_forward" }]""", "non_fast_forward")]
    [InlineData("""[{ "type": "creation" }, { "type": "update" }]""", "update")]
    public void Validate_FailsWhenVersionTagsCreationRulesetHasMissingOrDisallowedRules(string rulesJson, string expectedError)
    {
        Write(".github/rulesets/version_tags_creation.json", $$"""
            {
              "name": "version-tags-creation-gate",
              "target": "tag",
              "enforcement": "active",
              "bypass_actors": [{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "always" }],
              "conditions": { "ref_name": { "include": ["refs/tags/v*", "refs/tags/qualification-v*"], "exclude": [] } },
              "rules": {{rulesJson}}
            }
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain(expectedError);
    }

    [Theory]
    [InlineData("version_tags.json", """["refs/tags/v*"]""")]
    [InlineData("version_tags.json", """["refs/tags/qualification-v*"]""")]
    [InlineData("version_tags_creation.json", """["refs/tags/v*"]""")]
    [InlineData("version_tags_creation.json", """["refs/tags/qualification-v*"]""")]
    public void Validate_FailsWhenEitherTagRulesetOmitsReleaseOrQualificationTagPattern(string fileName, string includeRefsJson)
    {
        bool isCreation = fileName == "version_tags_creation.json";
        string name = isCreation ? "version-tags-creation-gate" : "version-tags-protection";
        string bypassJson = isCreation
            ? """[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "always" }]"""
            : "[]";
        string rulesJson = isCreation
            ? """[{ "type": "creation" }]"""
            : """[{ "type": "required_signatures" }, { "type": "deletion" }, { "type": "non_fast_forward" }]""";

        Write($".github/rulesets/{fileName}", $$"""
            {
              "name": "{{name}}",
              "target": "tag",
              "enforcement": "active",
              "bypass_actors": {{bypassJson}},
              "conditions": { "ref_name": { "include": {{includeRefsJson}}, "exclude": [] } },
              "rules": {{rulesJson}}
            }
            """);
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain("refs/tags/qualification-v*");
    }

    [Theory]
    [InlineData("fderuiter/cadence-clinical", "fderuiter/cadence-clinical")]
    [InlineData("https://github.com/fderuiter/cadence-clinical.git", "fderuiter/cadence-clinical")]
    [InlineData("git@github.com:fderuiter/cadence-clinical.git", "fderuiter/cadence-clinical")]
    public void TryParseRepository_ExtractsOwnerAndRepo(string raw, string expected)
    {
        RulesetService.TryParseRepository(raw, out string parsed).Should().BeTrue();
        parsed.Should().Be(expected);
    }

    [Fact]
    public void Sync_DryRun_ResolvesGitRemoteAndMakesZeroGhApiCalls()
    {
        var calls = new List<(string FileName, IReadOnlyList<string> Args)>();
        RulesetService.ProcessRunner runner = (_, file, args) =>
        {
            calls.Add((file, args));
            return file == "git"
                ? new RulesetService.ProcessOutcome(0, "git@github.com:owner/repo.git\n", "")
                : new RulesetService.ProcessOutcome(1, "", "unexpected gh call");
        };
        using var writer = new StringWriter();

        int exitCode = RulesetService.Sync(
            repoRoot: _root,
            dryRun: true,
            runner: runner,
            environment: _ => null,
            output: writer);

        exitCode.Should().Be(0);
        calls.Should().ContainSingle(c => c.FileName == "git");
        calls.Should().NotContain(c => c.FileName == "gh");
        writer.ToString().Should().Contain("Dry-run complete: 4 rulesets validated for owner/repo");
    }

    [Fact]
    public void Sync_LiveMode_UpdatesExistingAndCreatesMissingRulesets()
    {
        var ghCalls = new List<IReadOnlyList<string>>();
        RulesetService.ProcessRunner runner = (_, file, args) =>
        {
            if (file == "gh")
            {
                ghCalls.Add(args);
                if (args[0] == "api" && args[1] == "--paginate")
                {
                    return new RulesetService.ProcessOutcome(
                        0,
                        """[{"id": 42, "name": "main-branch-protection"}][{"id": 77, "name": "version-tags-protection"}]""",
                        "");
                }

                return new RulesetService.ProcessOutcome(0, "{}", "");
            }

            return new RulesetService.ProcessOutcome(1, "", "unexpected");
        };
        using var writer = new StringWriter();

        int exitCode = RulesetService.Sync(
            repoRoot: _root,
            dryRun: false,
            runner: runner,
            environment: key => key == "GITHUB_REPOSITORY" ? "owner/repo" : null,
            output: writer);

        exitCode.Should().Be(0, writer.ToString());
        ghCalls.Should().HaveCount(5);
        ghCalls[0].Should().Equal("api", "--paginate", "repos/owner/repo/rulesets?per_page=100");
        ghCalls[1].Should().ContainInOrder("api", "--method", "PUT", "repos/owner/repo/rulesets/42", "--input");
        ghCalls[2].Should().ContainInOrder("api", "--method", "POST", "repos/owner/repo/rulesets", "--input");
        ghCalls[3].Should().ContainInOrder("api", "--method", "PUT", "repos/owner/repo/rulesets/77", "--input");
        ghCalls[4].Should().ContainInOrder("api", "--method", "POST", "repos/owner/repo/rulesets", "--input");
    }

    [Fact]
    public void Sync_FailsWithNonZeroExitCode_WhenGhApiReturnsPermissionDenied()
    {
        int callIndex = 0;
        RulesetService.ProcessRunner runner = (_, _, _) =>
        {
            callIndex++;
            return callIndex == 1
                ? new RulesetService.ProcessOutcome(0, "[]", "")
                : new RulesetService.ProcessOutcome(1, "", "gh: Must have admin rights to Repository. (HTTP 403)");
        };
        using var writer = new StringWriter();

        int exitCode = RulesetService.Sync(
            repoRoot: _root,
            dryRun: false,
            repoOverride: "owner/repo",
            runner: runner,
            environment: _ => null,
            output: writer);

        exitCode.Should().Be(1, "permission errors must fail closed instead of being masked");
        writer.ToString().Should().Contain("HTTP 403");
    }

    [Fact]
    public void Validate_AndSync_BothFailClosedWhenRulesetsDirectoryIsAbsent()
    {
        Directory.Delete(Path.Combine(_root, ".github", "rulesets"), recursive: true);

        using var missingDirWriter = new StringWriter();
        RulesetService.Validate(_root, missingDirWriter)
            .Should().Be(1, "cadence check rulesets must fail closed when .github/rulesets is absent");
        missingDirWriter.ToString().Should().Contain("Directory '.github/rulesets' does not exist.");

        using var dryRunWriter = new StringWriter();
        RulesetService.Sync(repoRoot: _root, dryRun: true, repoOverride: "owner/repo", output: dryRunWriter)
            .Should().Be(0, dryRunWriter.ToString());
        dryRunWriter.ToString().Should().Contain("Dry-run validated CI Gate workflow coverage");

        using var syncWriter = new StringWriter();
        RulesetService.Sync(repoRoot: _root, dryRun: false, repoOverride: "owner/repo", output: syncWriter)
            .Should().Be(1, "non-dry-run cadence rulesets sync requires declarative ruleset files");
        syncWriter.ToString().Should().Contain("Directory '.github/rulesets' does not exist.");

        WriteCiWorkflow(ciGateNeeds: "[unit-tests]", ciGateIf: "always()", checkComplianceResult: false);
        using var brokenCiWriter = new StringWriter();
        RulesetService.Validate(_root, brokenCiWriter).Should().Be(1);
        brokenCiWriter.ToString().Should().Contain("Directory '.github/rulesets' does not exist.")
            .And.Contain("compliance", "CI Gate coverage must still run unconditionally when .github/rulesets is missing");

        using var brokenDryRunWriter = new StringWriter();
        RulesetService.Sync(repoRoot: _root, dryRun: true, repoOverride: "owner/repo", output: brokenDryRunWriter)
            .Should().Be(1);
        brokenDryRunWriter.ToString().Should().Contain("compliance");

        Directory.CreateDirectory(Path.Combine(_root, ".github", "rulesets"));
        using var emptyDirWriter = new StringWriter();
        RulesetService.Validate(_root, emptyDirWriter).Should().Be(1);
        emptyDirWriter.ToString().Should().Contain("No '*.json' ruleset files found in '.github/rulesets'.")
            .And.Contain("compliance", "CI Gate coverage must still run unconditionally when .github/rulesets is empty");
    }

    [Fact]
    public void Validate_AllowsPullRequestAdminBypassMode_AndRejectsInvalidBranchBypassActors()
    {
        WriteMainRulesetWithBypassActors("""[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "pull_request" }]""");
        using (var okWriter = new StringWriter())
        {
            RulesetService.Validate(_root, okWriter).Should().Be(0, okWriter.ToString());
        }

        foreach (string invalidModeActors in new[]
        {
            """[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "always" }]""",
            """[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "exempt" }]""",
            """[{ "actor_id": 5, "actor_type": "RepositoryRole" }]""",
        })
        {
            WriteMainRulesetWithBypassActors(invalidModeActors);
            using var errWriter = new StringWriter();

            RulesetService.Validate(_root, errWriter).Should().Be(1, $"branch bypass_actors '{invalidModeActors}' must fail closed");
            errWriter.ToString().Should().Contain("bypass_mode").And.Contain("pull_request");
        }

        foreach (string nonAdminActors in new[]
        {
            """[{ "actor_id": 2, "actor_type": "RepositoryRole", "bypass_mode": "pull_request" }]""",
            """[{ "actor_id": 5, "actor_type": "Team", "bypass_mode": "pull_request" }]""",
        })
        {
            WriteMainRulesetWithBypassActors(nonAdminActors);
            using var errWriter = new StringWriter();

            RulesetService.Validate(_root, errWriter).Should().Be(1, $"non-admin branch bypass_actors '{nonAdminActors}' must fail closed");
            errWriter.ToString().Should().Contain("repository admins");
        }
    }

    [Fact]
    public void Validate_FailsWhenNonVersionTagRulesetConfiguresBypassActors()
    {
        SeedValidFixture();
        Write(".github/rulesets/release_tags.json", """
            {
              "name": "release-tags-protection",
              "target": "tag",
              "enforcement": "active",
              "bypass_actors": [{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "always" }],
              "conditions": { "ref_name": { "include": ["refs/tags/rc-*"], "exclude": [] } },
              "rules": [{ "type": "deletion" }, { "type": "non_fast_forward" }]
            }
            """);
        using var extraTagWriter = new StringWriter();
        RulesetService.Validate(_root, extraTagWriter).Should().Be(1);
        extraTagWriter.ToString().Should().Contain("release_tags.json").And.Contain("bypass_actors");
    }

    [Fact]
    public void Validate_InPreCommitMode_ReadsStagedIndexBlobs_AndRejectsStagedDeletionsBypassViolationsAndCiGateDrift()
    {
        WriteMainRulesetWithBypassActors("""[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "pull_request" }]""");
        InitGitRepositoryAndCommitAll();

        // 1. Stage single-file deletion (`git rm --cached`) while leaving valid working-tree file on disk.
        RunGit("rm", "--cached", "-q", ".github/rulesets/main.json");
        File.Exists(Path.Combine(_root, ".github", "rulesets", "main.json")).Should().BeTrue();
        using (var reader = GitIndexReader.TryOpen(_root))
        using (var writer = new StringWriter())
        {
            reader.Should().NotBeNull();
            RulesetService.Validate(_root, writer, preCommit: true, indexReader: reader).Should().Be(1);
            writer.ToString().Should().Contain("Required ruleset file '.github/rulesets/main.json' is missing.");
        }

        QualityGateOrchestrator.RunQualityGates(gateName: "rulesets", preCommit: true, repoRoot: _root)
            .Should().Be(1, "pnpm cadence check --pre-commit must fail closed on staged ruleset deletions");

        // 2. Stage deletion of all ruleset files while leaving valid working-tree copies on disk.
        RunGit("rm", "--cached", "-q", ".github/rulesets/release_branches.json", ".github/rulesets/version_tags.json", ".github/rulesets/version_tags_creation.json");
        using (var reader = GitIndexReader.TryOpen(_root))
        using (var writer = new StringWriter())
        {
            RulesetService.Validate(_root, writer, preCommit: true, indexReader: reader).Should().Be(1);
            writer.ToString().Should().Contain("Directory '.github/rulesets' does not exist.");
        }

        // Restore staged rulesets and verify pre-commit passes.
        RunGit("checkout", "HEAD", "--", ".github/rulesets");
        QualityGateOrchestrator.RunQualityGates(gateName: "rulesets", preCommit: true, repoRoot: _root)
            .Should().Be(0);

        // 3. Stage bypass_mode: "always" in the index, then overwrite working-tree file with valid "pull_request".
        WriteMainRulesetWithBypassActors("""[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "always" }]""");
        RunGit("add", ".github/rulesets/main.json");
        WriteMainRulesetWithBypassActors("""[{ "actor_id": 5, "actor_type": "RepositoryRole", "bypass_mode": "pull_request" }]""");

        using (var reader = GitIndexReader.TryOpen(_root))
        using (var writer = new StringWriter())
        {
            RulesetService.Validate(_root, writer, preCommit: true, indexReader: reader).Should().Be(1);
            writer.ToString().Should().Contain("bypass_mode").And.Contain("always");
        }

        // 4. Stage valid ruleset, then stage broken CI Gate workflow while keeping working-tree ci.yml valid.
        RunGit("add", ".github/rulesets/main.json");
        WriteCiWorkflow(ciGateNeeds: "[unit-tests]", ciGateIf: "always()", checkComplianceResult: false);
        RunGit("add", ".github/workflows/ci.yml");
        WriteCiWorkflow(ciGateNeeds: "[unit-tests, container-security, compliance]", ciGateIf: "always()", checkComplianceResult: true);

        using (var reader = GitIndexReader.TryOpen(_root))
        using (var writer = new StringWriter())
        {
            RulesetService.Validate(_root, writer, preCommit: true, indexReader: reader).Should().Be(1);
            writer.ToString().Should().Contain("compliance");
        }

        RunGit("add", ".github/workflows/ci.yml");

        // 5. Stage deletion or edited-trigger omission on conflict-check.yml while keeping working-tree copy valid.
        RunGit("rm", "--cached", "-q", ".github/workflows/conflict-check.yml");
        File.Exists(Path.Combine(_root, ".github", "workflows", "conflict-check.yml")).Should().BeTrue();
        using (var reader = GitIndexReader.TryOpen(_root))
        using (var writer = new StringWriter())
        {
            RulesetService.Validate(_root, writer, preCommit: true, indexReader: reader).Should().Be(1);
            writer.ToString().Should().Contain("Required workflow '.github/workflows/conflict-check.yml' is missing.");
        }

        Write(".github/workflows/conflict-check.yml", """
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened]
              merge_group:
                branches: [main, release/*]
            jobs:
              conflict-check:
                name: Check for Merge Conflicts
                runs-on: ubuntu-latest
                steps:
                  - run: |
                      set -euo pipefail
                      git fetch --no-tags origin "+refs/heads/$BASE_REF:refs/remotes/origin/$BASE_REF" "+refs/pull/$PR_NUMBER/head:refs/remotes/origin/pr/$PR_NUMBER"
                      if ! git merge-tree --write-tree "refs/remotes/origin/$BASE_REF" "refs/remotes/origin/pr/$PR_NUMBER"; then
                        exit 1
                      fi
            """);
        RunGit("add", ".github/workflows/conflict-check.yml");
        Write(".github/workflows/conflict-check.yml", """
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened, edited]
              merge_group:
                branches: [main, release/*]
            jobs:
              conflict-check:
                name: Check for Merge Conflicts
                runs-on: ubuntu-latest
                steps:
                  - run: |
                      set -euo pipefail
                      git fetch --no-tags origin "+refs/heads/$BASE_REF:refs/remotes/origin/$BASE_REF" "+refs/pull/$PR_NUMBER/head:refs/remotes/origin/pr/$PR_NUMBER"
                      if ! git merge-tree --write-tree "refs/remotes/origin/$BASE_REF" "refs/remotes/origin/pr/$PR_NUMBER"; then
                        exit 1
                      fi
            """);

        using (var reader = GitIndexReader.TryOpen(_root))
        using (var writer = new StringWriter())
        {
            RulesetService.Validate(_root, writer, preCommit: true, indexReader: reader).Should().Be(1);
            writer.ToString().Should().Contain("edited");
        }

        RunGit("add", ".github/workflows/conflict-check.yml");
        QualityGateOrchestrator.RunQualityGates(gateName: "rulesets", preCommit: true, repoRoot: _root)
            .Should().Be(0);
    }

    [Fact]
    public void Validate_RejectsAlwaysBypassOnBranchRulesets_AndAcceptsPullRequestBypass()
    {
        WriteMainRuleset(
            strict: true,
            integrationId: RulesetService.GitHubActionsIntegrationId,
            firstCheck: "CI Gate",
            bypassMode: "always");
        using var writer = new StringWriter();

        RulesetService.Validate(_root, writer).Should().Be(1);
        writer.ToString().Should().Contain("restrict 'bypass_mode' to 'pull_request'");
    }

    [Fact]
    public void Validate_RequiresMergeQueueOnMain_AndMergeGroupWorkflowParity()
    {
        WriteMainRuleset(
            strict: true,
            integrationId: RulesetService.GitHubActionsIntegrationId,
            firstCheck: "CI Gate",
            includeMergeQueue: false);
        using var missingQueueWriter = new StringWriter();

        RulesetService.Validate(_root, missingQueueWriter).Should().Be(1);
        missingQueueWriter.ToString().Should().Contain("merge_queue");

        WriteMainRuleset(strict: true, integrationId: RulesetService.GitHubActionsIntegrationId, firstCheck: "CI Gate");
        Write(".github/workflows/conflict-check.yml", """
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened, edited]
            jobs:
              conflict-check:
                name: Check for Merge Conflicts
                runs-on: ubuntu-latest
                steps:
                  - run: |
                      set -euo pipefail
                      git fetch --no-tags origin "+refs/heads/$BASE_REF:refs/remotes/origin/$BASE_REF" "+refs/pull/$PR_NUMBER/head:refs/remotes/origin/pr/$PR_NUMBER"
                      if ! git merge-tree --write-tree "refs/remotes/origin/$BASE_REF" "refs/remotes/origin/pr/$PR_NUMBER"; then
                        exit 1
                      fi
            """);
        using var missingMergeGroupWriter = new StringWriter();

        RulesetService.Validate(_root, missingMergeGroupWriter).Should().Be(1);
        missingMergeGroupWriter.ToString().Should().Contain("merge_group");
    }

    [Fact]
    public void Sync_ProfilesControlStatusChecksAndMergeQueueProjection_AndRejectUnknownProfile()
    {
        var pausedPayloads = new List<string>();
        var activePayloads = new List<string>();

        RulesetService.ProcessRunner MakeRunner(List<string> payloads) => (_, file, args) =>
        {
            if (file == "gh")
            {
                if (args[0] == "api" && args[1] == "--paginate")
                {
                    return new RulesetService.ProcessOutcome(0, "[]", "");
                }

                int inputIdx = -1;
                for (int i = 0; i < args.Count - 1; i++)
                {
                    if (args[i] == "--input")
                    {
                        inputIdx = i + 1;
                        break;
                    }
                }

                inputIdx.Should().BeGreaterThan(0);
                payloads.Add(File.ReadAllText(args[inputIdx]));
                return new RulesetService.ProcessOutcome(0, "{}", "");
            }

            return new RulesetService.ProcessOutcome(1, "", "unexpected");
        };

        using var pausedWriter = new StringWriter();
        RulesetService.Sync(
            repoRoot: _root,
            dryRun: false,
            repoOverride: "owner/repo",
            profile: RulesetService.PausedActionsProfile,
            runner: MakeRunner(pausedPayloads),
            environment: _ => null,
            output: pausedWriter).Should().Be(0, pausedWriter.ToString());

        pausedPayloads.Should().HaveCount(4);
        using (var mainPausedDoc = JsonDocument.Parse(pausedPayloads[0]))
        {
            var ruleTypes = new List<string>();
            foreach (var rule in mainPausedDoc.RootElement.GetProperty("rules").EnumerateArray())
            {
                ruleTypes.Add(rule.GetProperty("type").GetString()!);
            }

            ruleTypes.Should().Equal("deletion", "non_fast_forward", "pull_request");
            mainPausedDoc.RootElement.GetProperty("bypass_actors")[0].GetProperty("bypass_mode").GetString()
                .Should().Be("pull_request");
        }

        using var activeWriter = new StringWriter();
        RulesetService.Sync(
            repoRoot: _root,
            dryRun: false,
            repoOverride: "owner/repo",
            profile: RulesetService.ActiveActionsProfile,
            runner: MakeRunner(activePayloads),
            environment: _ => null,
            output: activeWriter).Should().Be(0, activeWriter.ToString());

        activePayloads.Should().HaveCount(4);
        using (var mainActiveDoc = JsonDocument.Parse(activePayloads[0]))
        {
            var ruleTypes = new List<string>();
            foreach (var rule in mainActiveDoc.RootElement.GetProperty("rules").EnumerateArray())
            {
                ruleTypes.Add(rule.GetProperty("type").GetString()!);
            }

            ruleTypes.Should().Equal("deletion", "non_fast_forward", "pull_request", "required_status_checks", "merge_queue");
        }

        using var badProfileWriter = new StringWriter();
        RulesetService.Sync(
            repoRoot: _root,
            dryRun: true,
            repoOverride: "owner/repo",
            profile: "invalid-profile",
            output: badProfileWriter).Should().Be(1);
        badProfileWriter.ToString().Should().Contain("Unsupported ruleset profile");
    }

    private void SeedValidFixture()
    {
        WriteMainRuleset(strict: true, integrationId: RulesetService.GitHubActionsIntegrationId, firstCheck: "CI Gate");
        Write(".github/rulesets/release_branches.json", """
            {
              "name": "release-branches-protection",
              "target": "branch",
              "enforcement": "active",
              "bypass_actors": [
                {
                  "actor_id": 5,
                  "actor_type": "RepositoryRole",
                  "bypass_mode": "pull_request"
                }
              ],
              "conditions": { "ref_name": { "include": ["refs/heads/release/*"], "exclude": [] } },
              "rules": [
                { "type": "deletion" },
                { "type": "non_fast_forward" },
                { "type": "pull_request", "parameters": { "required_approving_review_count": 1, "require_code_owner_review": true } },
                {
                  "type": "required_status_checks",
                  "parameters": {
                    "strict_required_status_checks_policy": true,
                    "required_status_checks": [
                      { "context": "CI Gate", "integration_id": 15368 },
                      { "context": "Check for Merge Conflicts", "integration_id": 15368 }
                    ]
                  }
                }
              ]
            }
            """);
        Write(".github/rulesets/version_tags.json", """
            {
              "name": "version-tags-protection",
              "target": "tag",
              "enforcement": "active",
              "bypass_actors": [],
              "conditions": { "ref_name": { "include": ["refs/tags/v*", "refs/tags/qualification-v*"], "exclude": [] } },
              "rules": [
                { "type": "required_signatures" },
                { "type": "deletion" },
                { "type": "non_fast_forward" }
              ]
            }
            """);
        Write(".github/rulesets/version_tags_creation.json", """
            {
              "name": "version-tags-creation-gate",
              "target": "tag",
              "enforcement": "active",
              "bypass_actors": [
                {
                  "actor_id": 5,
                  "actor_type": "RepositoryRole",
                  "bypass_mode": "always"
                }
              ],
              "conditions": { "ref_name": { "include": ["refs/tags/v*", "refs/tags/qualification-v*"], "exclude": [] } },
              "rules": [
                { "type": "creation" }
              ]
            }
            """);
        WriteCiWorkflow(ciGateNeeds: "[unit-tests, container-security, compliance]", ciGateIf: "always()", checkComplianceResult: true);
        Write(".github/workflows/conflict-check.yml", """
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened, edited]
              merge_group:
                branches: [main, release/*]
            jobs:
              conflict-check:
                name: Check for Merge Conflicts
                runs-on: ubuntu-latest
                steps:
                  - run: |
                      set -euo pipefail
                      git fetch --no-tags origin "+refs/heads/$BASE_REF:refs/remotes/origin/$BASE_REF" "+refs/pull/$PR_NUMBER/head:refs/remotes/origin/pr/$PR_NUMBER"
                      if ! git merge-tree --write-tree "refs/remotes/origin/$BASE_REF" "refs/remotes/origin/pr/$PR_NUMBER"; then
                        exit 1
                      fi
            """);
    }

    private void WriteMainRuleset(
        bool strict,
        long integrationId,
        string firstCheck,
        string bypassMode = "pull_request",
        bool includeMergeQueue = true)
    {
        string strictJson = strict ? "true" : "false";
        string mergeQueueRule = includeMergeQueue
            ? """
                ,
                {
                  "type": "merge_queue",
                  "parameters": {
                    "check_response_timeout_minutes": 60,
                    "grouping_strategy": "ALLGREEN",
                    "max_entries_to_build": 5,
                    "max_entries_to_merge": 5,
                    "merge_method": "SQUASH",
                    "min_entries_to_merge": 1,
                    "min_entries_to_merge_wait_minutes": 5
                  }
                }
              """
            : "";
        Write(".github/rulesets/main.json", $$"""
            {
              "name": "main-branch-protection",
              "target": "branch",
              "enforcement": "active",
              "bypass_actors": [
                {
                  "actor_id": 5,
                  "actor_type": "RepositoryRole",
                  "bypass_mode": "{{bypassMode}}"
                }
              ],
              "conditions": { "ref_name": { "include": ["refs/heads/main"], "exclude": [] } },
              "rules": [
                { "type": "deletion" },
                { "type": "non_fast_forward" },
                { "type": "pull_request", "parameters": { "required_approving_review_count": 1, "require_code_owner_review": true } },
                {
                  "type": "required_status_checks",
                  "parameters": {
                    "strict_required_status_checks_policy": {{strictJson}},
                    "required_status_checks": [
                      { "context": "{{firstCheck}}", "integration_id": {{integrationId}} },
                      { "context": "Check for Merge Conflicts", "integration_id": {{RulesetService.GitHubActionsIntegrationId}} }
                    ]
                  }
                }{{mergeQueueRule}}
              ]
            }
            """);
    }

    private const string DefaultContainerGateBlock = """
                      if [ "$EVENT_NAME" = "pull_request" ] || [ "$EVENT_NAME" = "merge_group" ]; then
                        if [ "$CONTAINER_RESULT" != "success" ] && [ "$CONTAINER_RESULT" != "skipped" ]; then exit 1; fi
                      elif [ "$CONTAINER_RESULT" != "success" ]; then
                        exit 1
                      fi
        """;

    private static readonly string[] RequiredCiGateEnvVars =
    [
        "STATIC_AND_LINT_RESULT",
        "REPO_QUALITY_RESULT",
        "DOTNET_BUILD_RESULT",
        "DOTNET_QUALITY_RESULT",
        "NATIVE_AOT_BUILD_RESULT",
        "DOCS_BUILD_RESULT",
        "SECURITY_RESULT",
        "CONTAINER_SECURITY_PREFLIGHT_RESULT",
        "UNIT_TESTS_RESULT",
        "DOTNET_TEST_UNIT_RESULT",
        "DOTNET_TEST_POSTGRES_SHARD_RESULT",
        "DOTNET_TEST_POSTGRES_RESULT",
        "E2E_STATIC_A11Y_RESULT",
        "E2E_LIVE_STACK_RESULT",
        "COMPLIANCE_RESULT",
    ];

    [Theory]
    [InlineData("pull_request", "success", 0)]
    [InlineData("pull_request", "skipped", 1)]
    [InlineData("pull_request", "failure", 1)]
    [InlineData("pull_request", "cancelled", 1)]
    [InlineData("merge_group", "success", 0)]
    [InlineData("merge_group", "skipped", 1)]
    [InlineData("merge_group", "failure", 1)]
    public void CiWorkflowCiGate_RequiresRepoQualityOnPullRequestAndMergeGroup(
        string eventName,
        string repoQualityResult,
        int expectedExitCode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string repoRoot = FindRepositoryRoot();
        string ciPath = Path.Combine(repoRoot, ".github", "workflows", "ci.yml");
        string ciGateScript = ExtractCiGateScript(File.ReadAllLines(ciPath), repoRoot);
        var psi = new ProcessStartInfo("bash")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["EVENT_NAME"] = eventName;
        psi.Environment["REF_NAME"] = "refs/pull/42/merge";
        psi.Environment["CLASSIFY_RESULT"] = "success";
        psi.Environment["CLASSIFY_DOTNET"] = "false";
        psi.Environment["CLASSIFY_FRONTEND"] = "false";
        psi.Environment["CLASSIFY_DOCS"] = "false";
        psi.Environment["CLASSIFY_CI_PIPELINE"] = "false";
        psi.Environment["CLASSIFY_WORKFLOWS"] = "false";
        psi.Environment["CLASSIFY_CONTAINER_SCAN"] = "false";
        psi.Environment["CONTAINER_SECURITY_RESULT"] = "skipped";
        foreach (string requiredResultVar in RequiredCiGateEnvVars)
        {
            psi.Environment[requiredResultVar] = "success";
        }

        psi.Environment["REPO_QUALITY_RESULT"] = repoQualityResult;
        psi.ArgumentList.Add("-eo");
        psi.ArgumentList.Add("pipefail");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(ciGateScript);

        using var proc = Process.Start(psi)!;
        string stderr = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        proc.ExitCode.Should().Be(
            expectedExitCode,
            $"ci-gate must enforce repo-quality as required for event={eventName}, repo-quality={repoQualityResult}: {stdout}\n{stderr}");
    }

    [Fact]
    public void Validate_WhenCiGateDelegatesToExtractedScript_ResolvesWorkspaceAndFailsClosedWhenMissing()
    {
        Write(".github/workflows/ci.yml", """
            name: CI
            on:
              push:
                branches: [main, release/*]
              pull_request:
                branches: [main, release/*]
              merge_group:
                branches: [main, release/*]
            jobs:
              unit-tests:
                name: Frontend Unit Tests
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
              container-security:
                name: Container Build & Vulnerability Scan
                needs: [classify]
                if: always() && !cancelled() && (github.event_name == 'push' || (github.event_name == 'merge_group' && needs.classify.outputs.container_scan == 'true') || (github.event_name == 'pull_request' && needs.classify.outputs.container_scan == 'true'))
                runs-on: ubuntu-latest
                strategy:
                  matrix:
                    target: [gateway]
                steps:
                  - run: echo ok
              compliance:
                name: GxP Compliance & Qualification Reporting
                needs: [unit-tests]
                if: always() && needs.unit-tests.result == 'success'
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
              ci-gate:
                name: CI Gate
                needs: [unit-tests, container-security, compliance]
                if: always()
                runs-on: ubuntu-latest
                steps:
                  - name: Verify validation job outcomes
                    env:
                      EVENT_NAME: ${{ github.event_name }}
                      UNIT_RESULT: ${{ needs.unit-tests.result }}
                      CONTAINER_RESULT: ${{ needs.container-security.result }}
                      COMPLIANCE_RESULT: ${{ needs.compliance.result }}
                    run: bash scripts/ci/evaluate-ci-gate.sh
              classify:
                name: Classify Change
                if: github.event_name == 'pull_request' || github.event_name == 'merge_group'
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
            """);

        // Missing scripts/ci/evaluate-ci-gate.sh must fail closed.
        using (var missingWriter = new StringWriter())
        {
            RulesetService.Validate(_root, missingWriter).Should().Be(1);
            missingWriter.ToString().Should().Contain("scripts/ci/evaluate-ci-gate.sh");
        }

        // Present scripts/ci/evaluate-ci-gate.sh passes workspace validation.
        Write("scripts/ci/evaluate-ci-gate.sh", """
            #!/usr/bin/env bash
            set -euo pipefail
            if [ "$UNIT_RESULT" != "success" ]; then exit 1; fi
            if [ "$EVENT_NAME" = "pull_request" ] || [ "$EVENT_NAME" = "merge_group" ]; then
              if [ "$CONTAINER_RESULT" != "success" ] && [ "$CONTAINER_RESULT" != "skipped" ]; then exit 1; fi
            elif [ "$CONTAINER_RESULT" != "success" ]; then
              exit 1
            fi
            if [ "$COMPLIANCE_RESULT" != "success" ]; then exit 1; fi
            """);
        using (var validWriter = new StringWriter())
        {
            RulesetService.Validate(_root, validWriter).Should().Be(0, validWriter.ToString());
        }

        // Staged GitIndexReader validation inspects the staged copy of scripts/ci/evaluate-ci-gate.sh.
        InitGitRepositoryAndCommitAll();
        Write("scripts/ci/evaluate-ci-gate.sh", """
            #!/usr/bin/env bash
            set -euo pipefail
            if [ "$UNIT_RESULT" != "success" ]; then exit 1; fi
            """);
        RunGit("add", "scripts/ci/evaluate-ci-gate.sh");
        using var stagedWriter = new StringWriter();
        using var indexReader = GitIndexReader.TryOpen(_root);
        indexReader.Should().NotBeNull();
        RulesetService.Validate(_root, stagedWriter, preCommit: true, indexReader: indexReader).Should().Be(1);
        stagedWriter.ToString().Should().Contain("compliance");
    }

    private static string ExtractCiGateScript(string[] lines, string? repoRoot = null)
    {
        int jobIdx = Array.FindIndex(lines, l => l == "  ci-gate:");
        jobIdx.Should().BeGreaterThan(0);
        string jobBlock = string.Join('\n', lines[jobIdx..].TakeWhile((l, i) => i == 0 || l.Length == 0 || l.StartsWith("  ", StringComparison.Ordinal)));
        if (jobBlock.Contains("scripts/ci/evaluate-ci-gate.sh", StringComparison.Ordinal))
        {
            string scriptPath = Path.Combine(repoRoot ?? FindRepositoryRoot(), "scripts", "ci", "evaluate-ci-gate.sh");
            File.Exists(scriptPath).Should().BeTrue($"extracted ci-gate script must exist at {scriptPath}");
            return File.ReadAllText(scriptPath);
        }

        int runStart = Array.FindIndex(lines, jobIdx, l => l == "        run: |");
        runStart.Should().BeGreaterThan(jobIdx);
        var scriptLines = lines[(runStart + 1)..]
            .TakeWhile(l => l.Length == 0 || l.StartsWith("          ", StringComparison.Ordinal))
            .Select(l => l.Length >= 10 ? l[10..] : string.Empty);
        return string.Join('\n', scriptLines);
    }

    private void WriteCiWorkflow(
        string ciGateNeeds,
        string ciGateIf,
        bool checkComplianceResult,
        string containerSecurityIf = "always() && !cancelled() && (github.event_name == 'push' || (github.event_name == 'merge_group' && needs.classify.outputs.container_scan == 'true') || (github.event_name == 'pull_request' && needs.classify.outputs.container_scan == 'true'))",
        string classifyIf = "github.event_name == 'pull_request' || github.event_name == 'merge_group'",
        string containerGateBlock = DefaultContainerGateBlock)
    {
        string complianceCheck = checkComplianceResult
            ? "if [ \"$COMPLIANCE_RESULT\" != \"success\" ]; then exit 1; fi"
            : "echo skipped-check";
        Write(".github/workflows/ci.yml", $$$"""
            name: CI
            on:
              push:
                branches: [main, release/*]
              pull_request:
                branches: [main, release/*]
              merge_group:
                branches: [main, release/*]
            jobs:
              unit-tests:
                name: Frontend Unit Tests
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
              container-security:
                name: Container Build & Vulnerability Scan
                needs: [classify]
                if: {{{containerSecurityIf}}}
                runs-on: ubuntu-latest
                strategy:
                  matrix:
                    target: [gateway]
                steps:
                  - run: echo ok
              accessibility-e2e:
                name: Parallel E2E Accessibility Testing
                if: github.event_name == 'push'
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
              compliance:
                name: GxP Compliance & Qualification Reporting
                needs: [unit-tests]
                if: always() && needs.unit-tests.result == 'success'
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
              ci-gate:
                name: CI Gate
                needs: {{{ciGateNeeds}}}
                if: {{{ciGateIf}}}
                runs-on: ubuntu-latest
                steps:
                  - name: Verify validation job outcomes
                    env:
                      EVENT_NAME: ${{ github.event_name }}
                      UNIT_RESULT: ${{ needs.unit-tests.result }}
                      CONTAINER_RESULT: ${{ needs.container-security.result }}
                      COMPLIANCE_RESULT: ${{ needs.compliance.result }}
                    run: |
                      if [ "$UNIT_RESULT" != "success" ]; then exit 1; fi
            {{{containerGateBlock}}}
                      {{{complianceCheck}}}
              classify:
                name: Classify Change
                if: {{{classifyIf}}}
                runs-on: ubuntu-latest
                steps:
                  - run: echo ok
              release-and-archive:
                name: Call Production Pipeline
                needs: [compliance]
                if: github.event_name == 'push' && (github.ref == 'refs/heads/main' || startsWith(github.ref, 'refs/heads/release/') || startsWith(github.ref, 'refs/tags/v'))
                uses: ./.github/workflows/production-pipeline.yml
              deploy-docs:
                name: Call Deploy Docs
                needs: [compliance]
                if: github.event_name == 'push' && github.ref == 'refs/heads/main'
                uses: ./.github/workflows/deploy-docs.yml
            """);
    }

    private void WriteMainRulesetWithBypassActors(string bypassActorsJson)
    {
        Write(".github/rulesets/main.json", $$"""
            {
              "name": "main-branch-protection",
              "target": "branch",
              "enforcement": "active",
              "bypass_actors": {{bypassActorsJson}},
              "conditions": { "ref_name": { "include": ["refs/heads/main"], "exclude": [] } },
              "rules": [
                { "type": "deletion" },
                { "type": "non_fast_forward" },
                { "type": "pull_request", "parameters": { "required_approving_review_count": 1, "require_code_owner_review": true } },
                {
                  "type": "required_status_checks",
                  "parameters": {
                    "strict_required_status_checks_policy": true,
                    "required_status_checks": [
                      { "context": "CI Gate", "integration_id": {{RulesetService.GitHubActionsIntegrationId}} },
                      { "context": "Check for Merge Conflicts", "integration_id": {{RulesetService.GitHubActionsIntegrationId}} }
                    ]
                  }
                },
                {
                  "type": "merge_queue",
                  "parameters": {
                    "check_response_timeout_minutes": 60,
                    "grouping_strategy": "ALLGREEN",
                    "max_entries_to_build": 5,
                    "max_entries_to_merge": 5,
                    "merge_method": "SQUASH",
                    "min_entries_to_merge": 1,
                    "min_entries_to_merge_wait_minutes": 5
                  }
                }
              ]
            }
            """);
    }

    private void InitGitRepositoryAndCommitAll()
    {
        RunGit("init", "-q", "-b", "main");
        RunGit("config", "user.email", "tests@cadence.example");
        RunGit("config", "user.name", "Cadence Tests");
        RunGit("config", "commit.gpgsign", "false");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "seed rulesets and workflows");
    }

    private void RunGit(params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = _root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        string stderr = process.StandardError.ReadToEnd();
        _ = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, $"git {string.Join(' ', args)} failed: {stderr}");
    }

    private void Write(string relativePath, string content)
    {
        string fullPath = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private static string FindRepositoryRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Cadence.slnx")))
        {
            dir = Directory.GetParent(dir)?.FullName
                ?? throw new InvalidOperationException("Cadence.slnx not found above test directory.");
        }

        return dir;
    }
}
