using System;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public partial class LocalCiPlanTests
{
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
}
