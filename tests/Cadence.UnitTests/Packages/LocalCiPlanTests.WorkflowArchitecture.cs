using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Primitives;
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

        setupDotnetCount.Should().Be(21);
        cachedSetupDotnetCount.Should().Be(18);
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
        foreach (var job in CiWorkflowParser.ParseWorkflow(lines))
        {
            var stepBlocks = ExtractJobStepBlocks(lines, job.Key);
            bool restoresNuGet = job.Steps.Any(s =>
                s.Run is not null &&
                (s.Run.Contains("dotnet ", StringComparison.Ordinal) ||
                 s.Run.Contains("scripts/run-dotnet-test-tier.sh", StringComparison.Ordinal) ||
                 s.Run.Contains("scripts/run-postgres-test-shard.sh", StringComparison.Ordinal))) ||
                stepBlocks.Any(b => b.Contains("github/codeql-action/init@", StringComparison.Ordinal));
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

            foreach (string block in stepBlocks)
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
            "repo-sync.yml must serialize sync-adr, sync-doc-index, sync-parity, and sync-env independently so one target cannot cancel or replace another");
        repoSyncRaw.Should().Contain("group: sync-adr-register-${{ github.ref }}")
            .And.Contain("group: sync-doc-index-${{ github.ref }}")
            .And.Contain("group: sync-parity-views-${{ github.ref }}")
            .And.Contain("group: sync-env-registry-${{ github.ref }}");
        Regex.Matches(repoSyncRaw, @"cancel-in-progress:\s*false").Should().HaveCount(4);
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

        var parsedSetupNode = CiWorkflowParser.ParseWorkflow(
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


    private static List<string> FindJobsWithUnpopulatedPnpmCache(string workflowFile, string[] lines)
    {
        var violations = new List<string>();
        foreach (var job in CiWorkflowParser.ParseWorkflow(lines))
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
            if (Regex.IsMatch(line, @"^  ([A-Za-z0-9_-]+):\s*$"))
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
}
