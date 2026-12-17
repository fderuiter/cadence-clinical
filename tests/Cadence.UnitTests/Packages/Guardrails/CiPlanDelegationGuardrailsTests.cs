using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages.Guardrails;

public sealed class CiPlanDelegationGuardrailsTests : GuardrailsTestBase
{
    [Fact]
    public void CiPlan_SecretDetectionStep_DelegatesToSingleScopedCadenceSecurityGate_AndBaselineConfigRetainsCanonicalExcludeFilter()
    {
        var securityJob = CiPlan.Jobs.Single(j => j.Key == "security");
        securityJob.Steps.Select(s => s.Name).Should().NotContain("Run static analysis")
            .And.NotContain("Run detect-secrets against the baseline");

        var step = securityJob.Steps.Single(s => s.Name == "Run secret detection");
        step.RequiredTool.Should().BeNull("C# secret scanning requires no external Python tool");
        step.Commands.Should().HaveCount(2);
        step.Commands[0].Arguments.Should().Equal("scripts/run-cli.js", "check", "clean-secrets");
        step.Commands[0].ForwardsBaseRef.Should().BeFalse();
        step.Commands[1].Arguments.Should().Equal("scripts/run-cli.js", "check", "security");
        step.Commands[1].ForwardsBaseRef.Should().BeTrue();

        string repoRoot = QualityGateOrchestrator.FindRepoRoot();
        File.Exists(Path.Combine(repoRoot, ".secrets.baseline")).Should().BeFalse();
        string repoConfigPath = Path.Combine(repoRoot, SecretsBaselineCleanerService.ConfigFile);
        var repoBaseline = JsonNode.Parse(File.ReadAllText(repoConfigPath))!.AsObject();
        repoBaseline.ContainsKey("exclude").Should().BeFalse();
        var filter = repoBaseline["filters_used"]!.AsArray()
            .Select(n => n!.AsObject())
            .Single(o => o["path"]?.GetValue<string>() == "detect_secrets.filters.regex.should_exclude_file");
        filter["pattern"]!.AsArray().Select(p => p!.GetValue<string>())
            .Should().Equal(SecretsBaselineCleanerService.CanonicalExcludePattern);
    }

    [Fact]
    public void LocalCiRunner_SecretDetectionStep_ForwardsCustomBaseRef_AndPropagatesCliExitCode()
    {
        var securityJob = CiPlan.Jobs.Single(j => j.Key == "security");
        var step = securityJob.Steps.Single(s => s.Name == "Run secret detection");
        var onlyStepJob = new CiJob("security", "Security", [step]);
        var options = new LocalCiOptions(AllowMissingTools: false, AllowDbSkip: false, BaseRef: "origin/release/1.0");

        var capturedInvocations = new List<string[]>();
        int simulatedExitCode = 0;

        var env = new LocalCiEnvironment
        {
            RepoRoot = _tempDir,
            Run = (command, extra, _) =>
            {
                capturedInvocations.Add([.. command.Arguments, .. extra]);
                return simulatedExitCode;
            },
            IsToolOnPath = _ => true,
            ProbePostgres = () => new CiPostgresStatus(true, "ok"),
            FindFiles = (_, _) => [],
            DeleteDirectory = _ => { },
            FindSkippedDatabaseTests = (_, _) => [],
        };

        var passResult = LocalCiRunner.Run([onlyStepJob], options, env).Single();
        passResult.Outcome.Should().Be(CiOutcome.Passed);
        capturedInvocations.Should().HaveCount(2);
        capturedInvocations[0].Should().Equal("scripts/run-cli.js", "check", "clean-secrets");
        capturedInvocations[1].Should().Equal("scripts/run-cli.js", "check", "security", "--base", "origin/release/1.0");

        simulatedExitCode = 1;
        var failResult = LocalCiRunner.Run([onlyStepJob], options, env).Single();
        failResult.Outcome.Should().Be(CiOutcome.Failed);
    }

    [Fact]
    public void CiPlan_FrontendStyleAndLintStep_DelegatesEslintToCadenceCli()
    {
        var lintJob = CiPlan.Jobs.Single(j => j.Key == "static-and-lint");
        var step = lintJob.Steps.Single(s => s.Name == "Run frontend style and lint");

        step.EnvironmentIfPassed.Should().Contain(
            new CiEnvironmentIfPassed(
                "native-aot-build/Publish the CLI as Native AOT",
                "CADENCE_CLI_CACHE_HIT",
                "true"));
        step.Commands.Should().HaveCount(3);
        var eslintCmd = step.Commands[1];
        eslintCmd.FileName.Should().Be("node");
        eslintCmd.Arguments.Should().Equal("scripts/run-cli.js", "check", "eslint");
        eslintCmd.ForwardsBaseRef.Should().BeFalse("ci.yml runs check eslint unscoped across all tracked files");

        var typecheckCmd = step.Commands[2];
        typecheckCmd.FileName.Should().Be("pnpm");
        typecheckCmd.Arguments.Should().Equal("-r", "typecheck");
    }
}
