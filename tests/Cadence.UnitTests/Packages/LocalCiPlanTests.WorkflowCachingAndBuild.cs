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
        nodeCliSteps.Should().HaveCount(12);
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

        foreach (string coveredJob in new[] { "docs-build", "security", "unit-tests", "e2e-static-a11y", "e2e-live-stack" })
        {
            var installStep = CiPlan.Jobs.Single(j => j.Key == coveredJob)
                .Steps.Single(s => s.Name == "Set up Node.js and pnpm");
            installStep.CoveredBy.Should().Be("static-and-lint/Set up Node.js and pnpm");
            installStep.Commands.Select(c => c.Display).Should().Equal("pnpm install --frozen-lockfile");
        }

        CiPlan.Jobs.Single(j => j.Key == "repo-quality")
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
}
