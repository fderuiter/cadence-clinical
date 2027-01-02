using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public partial class LocalCiPlanTests
{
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

        var parsedJobs = CiWorkflowParser.ParseWorkflow(lines);
        var releaseJob = parsedJobs.Single(j => j.Key == "release-and-archive");
        var downloadDotnetStep = releaseJob.Steps.Single(s => s.Name == "Download Verified .NET Test Evidence");
        var downloadBrowserStep = releaseJob.Steps.Single(s => s.Name == "Download Verified Browser-to-Database Test Evidence");
        var verifyEvidenceStep = releaseJob.Steps.Single(s => s.Name == "Verify Combined Database and Browser Test Evidence");
        var generateStep = releaseJob.Steps.Single(s => s.Name == "Generate GxP Reports");

        downloadDotnetStep.Uses.Should().Be("./.github/actions/download-verified-artifact");
        downloadBrowserStep.Uses.Should().Be("./.github/actions/download-verified-artifact");
        verifyEvidenceStep.Run.Should().Contain("bash scripts/check-dotnet-unit-test-results.sh TestResults/gxp/dotnet-unit")
            .And.Contain("bash scripts/check-database-test-results.sh");

        int verifyIndex = releaseJob.Steps.ToList().IndexOf(verifyEvidenceStep);
        int generateIndex = releaseJob.Steps.ToList().IndexOf(generateStep);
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
            .And.Contain("prewarm-dotnet-restore:")
            .And.Contain("uses: ./.github/actions/docker-buildx-cached")
            .And.Contain("mode: preflight-restore")
            .And.Contain("mode: build")
            .And.Contain("target-name: ${{ matrix.target }}")
            .And.Contain("provenance: \"false\"")
            .And.NotContain("docker/setup-buildx-action@")
            .And.NotContain("docker/build-push-action@")
            .And.NotContain("mode=max");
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
            "repo-sync.yml must serialize sync-adr, sync-doc-index, sync-parity, and sync-env independently so one target cannot cancel or replace another");
        repoSyncRaw.Should().Contain("group: sync-adr-register-${{ github.ref }}")
            .And.Contain("group: sync-doc-index-${{ github.ref }}")
            .And.Contain("group: sync-parity-views-${{ github.ref }}")
            .And.Contain("group: sync-env-registry-${{ github.ref }}");
        Regex.Matches(repoSyncRaw, @"cancel-in-progress:\s*false").Should().HaveCount(4);
        stitchSyncRaw.Should().Contain("runs-on: ubuntu-slim");

        string[] ciLines = File.ReadAllLines(Path.Combine(workflowsDir, "ci.yml"));
        var ciGateBlocks = ExtractJobStepBlocks(ciLines, "ci-gate");
        ciGateBlocks.Should().ContainSingle(b => b.Contains("bash scripts/ci/evaluate-ci-gate.sh", StringComparison.Ordinal));

        string ciGateScript = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "ci", "evaluate-ci-gate.sh"));
        ciGateScript.Should().Contain("GITHUB_STEP_SUMMARY");
    }
}
