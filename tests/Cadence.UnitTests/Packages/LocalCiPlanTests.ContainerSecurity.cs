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

        string[] classifyLines = File.ReadAllLines(Path.Combine(RepoRoot(), "scripts", "ci", "classify-changes.sh"));
        var excludedLine = classifyLines
            .Select(l => l.Trim())
            .Single(l => l.StartsWith("packages/cli/**/*.cs", StringComparison.Ordinal) && l.EndsWith(')'));
        var workflowExcludedGlobs = excludedLine.TrimEnd(')').Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        CiPlan.ContainerScanExcludedGlobs.Should().Equal(workflowExcludedGlobs);

        var triggerLine = classifyLines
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
}
