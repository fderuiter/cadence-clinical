using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages.Guardrails;

public sealed class WorkflowSecurityGuardrailsTests : GuardrailsTestBase
{
    [Fact]
    public void WorkflowSecurityGate_AnswersActionPinningAliases_AndScopesToStagedWorkflowFiles()
    {
        var gate = QualityGates.Find("workflow-security")!;
        QualityGates.Find("action-pinning").Should().BeSameAs(gate);
        QualityGates.Find("check-action-pinning").Should().BeSameAs(gate);
        gate.TakesFiles.Should().BeTrue();

        Write("README.md", "# Docs change\n");
        Write(".github/workflows/ci.yml",
            """
            name: CI
            on: push
            jobs:
              build:
                runs-on: ubuntu-latest
                steps:
                  - uses: actions/checkout@v4
            """);

        gate.Run(new GateContext(_tempDir, ["README.md"], PreCommit: true)).Should().BeTrue(
            "staging non-workflow files must skip untouched workflow files in pre-commit mode");
        gate.Run(new GateContext(_tempDir, [".github/workflows/ci.yml"], PreCommit: true)).Should().BeFalse(
            "staging an unpinned workflow file must fail workflow-security in pre-commit mode");
    }

    [Fact]
    public void YamlValidator_AcceptsAllRepositoryYamlFiles()
    {
        string repoRoot = QualityGateOrchestrator.FindRepoRoot();

        YamlSyntaxValidatorService.ValidateYaml(repoRoot: repoRoot).Should().Be(0);
    }

    [Theory]
    [InlineData("jobs:\n\tbuild:\n    runs-on: ubuntu-latest\n", "Tabs are not allowed")]
    [InlineData("name: \"unterminated\non: push\n", "Unclosed double-quoted")]
    [InlineData("name: 'unterminated\non: push\n", "Unclosed single-quoted")]
    [InlineData("name: \"bad\\qescape\"\n", "Invalid escape sequence")]
    [InlineData("foo: bar: baz\n", "Nested mapping colon")]
    [InlineData("jobs:\n  build: 1\n  build: 2\n", "Duplicate mapping key")]
    [InlineData("items: [1, 2\n", "Unclosed flow collection")]
    [InlineData("items: [1, 2}\n", "Mismatched flow bracket")]
    [InlineData("parent:\n    child1: 1\n  bad_dedent: 2\n", "Bad indentation")]
    public void YamlValidator_RejectsMalformedYaml(string content, string expectedError)
    {
        var errors = YamlSyntaxValidatorService.ValidateContent(content, "broken.yml");

        errors.Should().NotBeEmpty();
        string.Join("\n", errors).Should().Contain(expectedError);
    }

    [Fact]
    public void ActionlintAndHadolintGates_FailClosedWhenMissing_AndValidateStagedBlobsFromCadenceBin()
    {
        InitGitRepo();
        Write(".github/workflows/ci.yml", "name: CI\non: INVALID_WORKFLOW_MARKER\n");
        Write("docker/Dockerfile.api", "FROM ubuntu:24.04\n# INVALID_DOCKERFILE_MARKER\n");
        Write("scripts/resolve_dotnet_env.sh", "#!/bin/sh\nexport DOTNET_READY=1\n");
        Write("scripts/deploy.sh", "#!/bin/sh\n# INVALID_SHELL_MARKER\n");
        Write(".githooks/pre-commit", "#!/bin/sh\n. scripts/resolve_dotnet_env.sh\n# INVALID_SHELL_MARKER\n");
        RunGit("add", ".");

        // Mask files on disk with clean content so only staged index inspection catches them.
        Write(".github/workflows/ci.yml", "name: CI\non: push\n");
        Write("docker/Dockerfile.api", "FROM ubuntu:24.04\n");
        Write("scripts/deploy.sh", "#!/bin/sh\necho ok\n");
        Write(".githooks/pre-commit", "#!/bin/sh\n. scripts/resolve_dotnet_env.sh\necho ok\n");

        var emptyPathEnv = new Dictionary<string, string?>(StringComparer.Ordinal) { ["PATH"] = _tempDir };
        CliLinterGateService.RunActionlint(_tempDir, [".github/workflows/ci.yml"], preCommit: true, getEnvironmentVariable: k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(1, "actionlint gate must fail closed when binary is missing");
        CliLinterGateService.RunHadolint(_tempDir, ["docker/Dockerfile.api"], preCommit: true, getEnvironmentVariable: k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(1, "hadolint gate must fail closed when binary is missing");
        CliLinterGateService.ResolveShellcheck(_tempDir, k => emptyPathEnv.GetValueOrDefault(k))
            .Should().BeNull("shellcheck resolution must return null when binary is missing");
        CliLinterGateService.RunShellcheck(_tempDir, ["scripts/deploy.sh"], preCommit: true, getEnvironmentVariable: k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(1, "shellcheck gate must fail closed when binary is missing");

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        CreateCadenceBinLinterStubs();
        CliLinterGateService.ResolveShellcheck(_tempDir, k => emptyPathEnv.GetValueOrDefault(k))
            .Should().NotBeNull("shellcheck resolution must prefer .cadence/bin");
        using var reader = GitIndexReader.TryOpen(_tempDir);
        CliLinterGateService.RunActionlint(_tempDir, [".github/workflows/ci.yml"], preCommit: true, reader, k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(1, "actionlint must validate staged workflow blob even when working tree is clean");
        CliLinterGateService.RunHadolint(_tempDir, ["docker/Dockerfile.api"], preCommit: true, reader, k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(1, "hadolint must validate staged Dockerfile blob even when working tree is clean");
        CliLinterGateService.RunShellcheck(_tempDir, ["scripts/deploy.sh"], preCommit: true, reader, k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(1, "shellcheck must validate staged *.sh blob even when working tree is clean");
        CliLinterGateService.RunShellcheck(_tempDir, [".githooks/pre-commit"], preCommit: true, reader, k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(1, "shellcheck must validate staged .githooks/* blob even when working tree is clean");

        // Now stage the clean versions and verify all three gates pass (including -x cross-file sourcing for .githooks/pre-commit).
        RunGit("add", ".");
        using var cleanReader = GitIndexReader.TryOpen(_tempDir);
        CliLinterGateService.RunActionlint(_tempDir, [".github/workflows/ci.yml"], preCommit: true, cleanReader, k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(0);
        CliLinterGateService.RunHadolint(_tempDir, ["docker/Dockerfile.api"], preCommit: true, cleanReader, k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(0);
        CliLinterGateService.RunShellcheck(_tempDir, ["scripts/deploy.sh", ".githooks/pre-commit"], preCommit: true, cleanReader, k => emptyPathEnv.GetValueOrDefault(k))
            .Should().Be(0);
    }

    [Fact]
    public void GitAttributes_MarksGeneratedArtifactsAsLinguistGenerated_PreservesBinaryAndSeedRules_AndDefinesZeroMergeDrivers()
    {
        string repoRoot = QualityGateOrchestrator.FindRepoRoot();
        string gitAttributesPath = Path.Combine(repoRoot, ".gitattributes");
        File.Exists(gitAttributesPath).Should().BeTrue();

        string[] activeLines = File.ReadAllLines(gitAttributesPath)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToArray();

        activeLines.Should().NotBeEmpty();
        activeLines.Should().OnlyContain(
            line => !line.Contains("merge=", StringComparison.OrdinalIgnoreCase),
            "ADR-2532 prohibits custom merge drivers and merge=union in .gitattributes");

        string[] generatedPaths =
        [
            "pnpm-lock.yaml",
            "docs/openapi/execution_openapi.json",
            "docs/openapi/platform_openapi.json",
            "docs/openapi/assure_openapi.json",
            "apps/web/src/api/generated/execution.ts",
            "apps/web/src/api/types.ts",
            "docs/api/index.md",
            "docs/api/execution.md",
            "docs/schema/README.md",
            "docs/schema/execution.md",
            "docs/SDLC/Requirements_Traceability_Matrix.md",
            "docs/SDLC/IQ_OQ_PQ_Execution_Report.md",
            "docs/SDLC/runs/IQ_OQ_PQ_Execution_Report_20260822_042845.md",
            "apps/execution/src/Infrastructure/Persistence/Migrations/20260905174215_AddExecutionSubjectsSlice.Designer.cs",
            "products/folio/Cadence.Products.Folio.Ecrf/Infrastructure/Migrations/20261020043127_FormInstances.Designer.cs",
            "packages/kernel/src/Cadence.Kernel.Persistence/Migrations/20261120152149_CommercialSubscriptionsAndEntitlements.Designer.cs",
            "apps/execution/src/Infrastructure/Persistence/Migrations/ExecutionDbContextModelSnapshot.cs",
            "products/folio/Cadence.Products.Folio.Ecrf/Infrastructure/Migrations/ExecutionModuleDbContextModelSnapshot.cs",
            "packages/kernel/src/Cadence.Kernel.Persistence/Migrations/KernelDbContextModelSnapshot.cs",
        ];

        var generatedAttrs = CheckGitAttributes(repoRoot, ["linguist-generated", "merge"], generatedPaths);
        foreach (string path in generatedPaths)
        {
            generatedAttrs[(path, "linguist-generated")].Should().Be(
                "true",
                $"{path} is machine-generated and must be marked linguist-generated=true");
            generatedAttrs[(path, "merge")].Should().Be(
                "unspecified",
                $"{path} must not define a custom merge driver or merge=union");
        }

        string[] handAuthoredPaths =
        [
            "README.md",
            "docs/openapi/README.md",
            "apps/web/src/App.vue",
            "apps/execution/src/Infrastructure/Persistence/Migrations/20260905174215_AddExecutionSubjectsSlice.cs",
            "packages/kernel/src/Cadence.Standards/Seed/manifest.json",
            "packages/kernel/src/Cadence.Standards/Blocks/demographics.json",
            "baselines/secrets/config.json",
        ];

        var handAuthoredAttrs = CheckGitAttributes(repoRoot, ["linguist-generated", "merge"], handAuthoredPaths);
        foreach (string path in handAuthoredPaths)
        {
            handAuthoredAttrs[(path, "linguist-generated")].Should().Be(
                "unspecified",
                $"{path} is hand-authored or seed/baseline data and must not be marked linguist-generated");
            handAuthoredAttrs[(path, "merge")].Should().Be(
                "unspecified",
                $"{path} must not define a custom merge driver or merge=union");
        }

        string[] binaryPaths = ["artifact.docx", "protocol.pdf", "diagram.png", "photo.jpg", "favicon.ico"];
        var binaryAttrs = CheckGitAttributes(repoRoot, ["binary"], binaryPaths);
        foreach (string path in binaryPaths)
        {
            binaryAttrs[(path, "binary")].Should().Be("set", $"{path} must preserve its binary rule in .gitattributes");
        }

        string[] standardsSeedPaths =
        [
            "packages/kernel/src/Cadence.Standards/Seed/manifest.json",
            "packages/kernel/src/Cadence.Standards/Blocks/demographics.json",
        ];
        var seedAttrs = CheckGitAttributes(repoRoot, ["text"], standardsSeedPaths);
        foreach (string path in standardsSeedPaths)
        {
            seedAttrs[(path, "text")].Should().Be("unset", $"{path} must preserve its -text checksum rule in .gitattributes");
        }
    }
}
