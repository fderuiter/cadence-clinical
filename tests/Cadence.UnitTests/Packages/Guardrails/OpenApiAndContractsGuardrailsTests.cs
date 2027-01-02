using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages.Guardrails;

[Collection(ProcessEnvironmentMutationCollection.Name)]
public sealed class OpenApiAndContractsGuardrailsTests : GuardrailsTestBase
{
    [Fact]
    public void FindRepoRoot_ResolvesRepositoryFromNestedSubdirectory()
    {
        Write("Cadence.slnx", "\n");
        string nestedDir = Path.Combine(_tempDir, "apps", "web", "src", "components");
        Directory.CreateDirectory(nestedDir);

        string originalCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(nestedDir);
            string expected = Path.GetFullPath(_tempDir);
            Path.GetFullPath(PreCommitOpenApiService.FindRepoRoot()).Should().Be(expected);
            Path.GetFullPath(QualityGateOrchestrator.FindRepoRoot()).Should().Be(expected);
            Path.GetFullPath(FrontendQualityGateService.FindRepoRoot()).Should().Be(expected);
            Path.GetFullPath(AdrValidatorService.FindRepoRoot()).Should().Be(expected);
            Path.GetFullPath(PublicBundleValidatorService.FindRepoRoot()).Should().Be(expected);
            Path.GetFullPath(DeidComplianceService.FindRepoRoot()).Should().Be(expected);
        }
        finally
        {
            Directory.SetCurrentDirectory(originalCwd);
        }
    }

    [Fact]
    public void PreCommitOpenApiService_ClassifiesBackendContractAndEfCoreSchemaPaths()
    {
        string realRepoRoot = PreCommitOpenApiService.FindRepoRoot();

        var none = PreCommitOpenApiService.AnalyzeBackendContractChanges(["apps/web/src/App.vue", "docs/cli.md"], realRepoRoot);
        none.ShouldExport.Should().BeFalse();
        none.HasCsharpFiles.Should().BeFalse();

        var serviceOnly = PreCommitOpenApiService.AnalyzeBackendContractChanges(["platform/host/Cadence.Platform.Host/CoreEndpoints.cs"], realRepoRoot);
        serviceOnly.ShouldExport.Should().BeTrue();
        serviceOnly.TargetServices.Should().Equal("platform");
        serviceOnly.HasCsharpFiles.Should().BeTrue();

        var kernelDomain = PreCommitOpenApiService.AnalyzeBackendContractChanges(
            ["packages/kernel/src/Cadence.Kernel.Domain/Entities/Study.cs"],
            realRepoRoot);
        kernelDomain.ShouldExport.Should().BeTrue();
        kernelDomain.TargetServices.Should().Equal("kernel", "platform");
        kernelDomain.HasCsharpFiles.Should().BeTrue();

        var executionModule = PreCommitOpenApiService.AnalyzeBackendContractChanges(
            ["products/folio/Cadence.Products.Folio.Ecrf/FolioEcrfModule.cs"],
            realRepoRoot);
        executionModule.ShouldExport.Should().BeTrue();
        executionModule.TargetServices.Should().Equal("execution_forms", "platform");
        executionModule.HasCsharpFiles.Should().BeTrue();

        var sharedContracts = PreCommitOpenApiService.AnalyzeBackendContractChanges(["packages/contracts/src/StudyDto.cs"], realRepoRoot);
        sharedContracts.ShouldExport.Should().BeTrue();
        sharedContracts.TargetServices.Should().Equal("ctms", "econsent", "etmf", "interop", "kernel", "notifications", "payments");
        sharedContracts.HasCsharpFiles.Should().BeTrue();

        var nonExporterProjects = PreCommitOpenApiService.AnalyzeBackendContractChanges(
            ["packages/testing/src/FakeClock.cs", "apps/gateway/src/Program.cs"],
            realRepoRoot);
        nonExporterProjects.ShouldExport.Should().BeFalse("neither packages/testing nor apps/gateway is referenced by an OpenAPI-exporting host");
        nonExporterProjects.TargetServices.Should().BeNull();
        nonExporterProjects.HasCsharpFiles.Should().BeTrue();

        foreach (string globalBuildFile in new[]
        {
            "Cadence.slnx",
            "global.json",
            "Directory.Build.props",
            "Directory.Build.targets",
            "Directory.Packages.props",
        })
        {
            var globalChange = PreCommitOpenApiService.AnalyzeBackendContractChanges([globalBuildFile], realRepoRoot);
            globalChange.ShouldExport.Should().BeTrue($"{globalBuildFile} can alter all backend OpenAPI contracts");
            globalChange.TargetServices.Should().BeNull($"{globalBuildFile} triggers an unscoped all-service export");
            globalChange.HasCsharpFiles.Should().BeTrue();
        }

        PreCommitOpenApiService.AffectsEfCoreSchema("apps/web/src/models/FormModel.ts").Should().BeFalse();
        PreCommitOpenApiService.AffectsEfCoreSchema("docs/schema/index.md").Should().BeFalse();
        PreCommitOpenApiService.AffectsEfCoreSchema("apps/econsent/src/Domain/ConsentEntity.cs").Should().BeTrue();
        PreCommitOpenApiService.AffectsEfCoreSchema("packages/kernel/src/Cadence.Kernel.Persistence/Migrations/20260101_Init.cs").Should().BeTrue();
    }

    [Fact]
    public void ApiClientValidatorService_ScopesPreCommitRunsToOpenApiFrontendAndCanvasContractInputs()
    {
        ApiClientValidatorService.AffectsApiClients(_tempDir, "README.md").Should().BeFalse();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "packages/kernel/src/Cadence.Kernel.Domain/Study.cs").Should().BeFalse();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "packages/testing/src/FakeClock.cs").Should().BeFalse();

        ApiClientValidatorService.AffectsApiClients(_tempDir, "docs/openapi/ctms_openapi.json").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "apps/web/src/App.vue").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "apps/subject-portal/src/main.ts").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "packages/ui/src/index.ts").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "packages/usdm-schemas/src/index.ts").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "scripts/generate-api-types.js").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "scripts/generate-canvas-contracts.js").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "packages/kernel/src/Cadence.Kernel.Abstractions/References/NodeKinds.cs").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "packages/security/src/Rbac/PermissionMatrix.cs").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "pnpm-lock.yaml").Should().BeTrue();
        ApiClientValidatorService.AffectsApiClients(_tempDir, "package.json").Should().BeTrue();

        // Fixture _tempDir has no apps/web/tsconfig.json: irrelevant pre-commit paths skip cleanly (0),
        // whereas relevant paths or unscoped runs fail closed (1).
        ApiClientValidatorService.ValidateApiClients(_tempDir, targetFiles: ["README.md"], preCommit: true).Should().Be(0);
        ApiClientValidatorService.ValidateApiClients(_tempDir, targetFiles: ["docs/openapi/ctms_openapi.json"], preCommit: true).Should().Be(1);
        ApiClientValidatorService.ValidateApiClients(_tempDir).Should().Be(1);
    }

    [Fact]
    public void ReadmeOnlyPreCommit_SkipsPackageAuditsTypecheckAndOpenApiExporterOffline()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Write("README.md", "# Cadence Clinical\n");
        Write("docs/SDLC/vulnerability_exclusions_ledger.json", "[]\n");
        Directory.CreateDirectory(Path.Combine(_tempDir, "docs", "openapi"));
        ApiDocsGeneratorService.GenerateApiDocs(repoRoot: _tempDir).Should().Be(0);

        string sentinelBin = Path.Combine(_tempDir, "sentinel-bin");
        string invocationsLog = Path.Combine(_tempDir, "forbidden-tools.log");
        Directory.CreateDirectory(sentinelBin);

        foreach (string tool in new[] { "dotnet", "pnpm", "pip-audit", "tsc" })
        {
            string scriptPath = Path.Combine(sentinelBin, tool);
            File.WriteAllText(scriptPath, $"#!/bin/sh\necho {tool} >> \"{invocationsLog}\"\nexit 99\n");
            File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        string originalPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        try
        {
            Environment.SetEnvironmentVariable("PATH", $"{sentinelBin}:/usr/bin:/bin");

            var context = new GateContext(_tempDir, ["README.md"], PreCommit: true);
            QualityGates.Find("typecheck")!.Run(context).Should().BeTrue();
            QualityGates.Find("vulnerabilities")!.Run(context).Should().BeTrue();
            QualityGates.Find("api-clients")!.Run(context).Should().BeTrue();
            QualityGates.Find("openapi")!.Run(context).Should().BeTrue();

            File.Exists(invocationsLog).Should().BeFalse(
                "staging only README.md must complete typecheck, vulnerabilities, api-clients, and openapi offline without invoking dotnet, pnpm, pip-audit, or tsc");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }
}
