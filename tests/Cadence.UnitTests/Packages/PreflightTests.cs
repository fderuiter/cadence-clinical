using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Cadence.Cli.Commands;
using Cadence.Cli.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public class PreflightTests
{
    private sealed class FakeEnvHarness
    {
        public List<string> Processes { get; } = [];
        public List<string> Gates { get; } = [];
        public Dictionary<string, int> ProcessExitCodes { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> GateExitCodes { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string?> CsprojMap { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ExistingFiles { get; } = new(StringComparer.Ordinal);
        public bool BackendOpenApiAffected { get; set; }
        public Func<string, bool> ApiClientsPredicate { get; set; } = static _ => false;
        public PreflightDiffResult DiffResult { get; set; } = new(true, "origin/main", []);

        public PreflightEnvironment Build() => new()
        {
            RepoRoot = "/repo",
            ResolveChangedFiles = _ => DiffResult,
            FindNearestCsproj = file => CsprojMap.GetValueOrDefault(file),
            AffectsBackendOpenApi = _ => BackendOpenApiAffected,
            AffectsApiClients = file => ApiClientsPredicate(file),
            FileExists = rel => ExistingFiles.Count == 0 || ExistingFiles.Contains(rel),
            RunProcess = (fileName, args) =>
            {
                string line = $"{fileName} {string.Join(' ', args)}";
                Processes.Add(line);
                foreach (var (key, code) in ProcessExitCodes)
                {
                    if (line.Contains(key, StringComparison.Ordinal))
                    {
                        return code;
                    }
                }

                return 0;
            },
            RunQualityGate = (gate, targetFiles, baseRef) =>
            {
                string suffix;
                if (baseRef is not null)
                {
                    suffix = $" --base {baseRef}";
                }
                else if (targetFiles is not null)
                {
                    suffix = $" [{string.Join(',', targetFiles)}]";
                }
                else
                {
                    suffix = string.Empty;
                }

                Gates.Add($"{gate}{suffix}");
                return GateExitCodes.GetValueOrDefault(gate);
            },
        };
    }

    [Fact]
    public void BuildPlan_CSharpOnlyChanges_ScopesFormatAndReleaseBuildToTouchedProjects_AndSkipsFrontendAndOpenApi()
    {
        var harness = new FakeEnvHarness();
        harness.CsprojMap["packages/cli/src/Commands/PreflightCommand.cs"] = "packages/cli/src/Cadence.Cli.csproj";
        harness.CsprojMap["packages/cli/src/Services/PreflightRunner.cs"] = "packages/cli/src/Cadence.Cli.csproj";
        harness.CsprojMap["tests/Cadence.UnitTests/Packages/PreflightTests.cs"] = "tests/Cadence.UnitTests/Cadence.UnitTests.csproj";

        var env = harness.Build();
        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            [
                "packages/cli/src/Commands/PreflightCommand.cs",
                "packages/cli/src/Services/PreflightRunner.cs",
                "tests/Cadence.UnitTests/Packages/PreflightTests.cs",
            ],
            env);

        plan.IsFullScope.Should().BeFalse();
        plan.RunWhitespaceFormat.Should().BeTrue();
        plan.CSharpFormatFiles.Should().Equal(
            "packages/cli/src/Commands/PreflightCommand.cs",
            "packages/cli/src/Services/PreflightRunner.cs",
            "tests/Cadence.UnitTests/Packages/PreflightTests.cs");
        plan.ReleaseBuildTargets.Should().Equal(
            "packages/cli/src/Cadence.Cli.csproj",
            "tests/Cadence.UnitTests/Cadence.UnitTests.csproj");
        plan.RunFileSizeSentinel.Should().BeTrue();
        plan.RunSecurityAndDeid.Should().BeTrue();
        plan.RunFrontendChecks.Should().BeFalse();
        plan.RunOpenApi.Should().BeFalse();
        plan.RunApiClients.Should().BeFalse();
    }

    [Fact]
    public void BuildPlan_GlobalMsBuildChange_PromotesReleaseBuildToCadenceSln()
    {
        var harness = new FakeEnvHarness();
        var env = harness.Build();

        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            ["Directory.Build.props"],
            env);

        plan.RunWhitespaceFormat.Should().BeTrue();
        plan.ReleaseBuildTargets.Should().Equal(PreflightPlanner.SolutionFile);
    }

    [Fact]
    public void BuildPlan_JsTsChanges_EnablesPrettierEslintTypecheck_AndSkipsDotnetFormatAndBuild()
    {
        var harness = new FakeEnvHarness
        {
            ApiClientsPredicate = f => f.StartsWith("apps/web/", StringComparison.Ordinal),
        };
        var env = harness.Build();

        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            ["apps/web/src/components/StudyCard.vue", "apps/web/src/utils/format.ts"],
            env);

        plan.RunWhitespaceFormat.Should().BeFalse();
        plan.ReleaseBuildTargets.Should().BeEmpty();
        plan.RunFrontendChecks.Should().BeTrue();
        plan.FrontendPrettierFiles.Should().Equal("apps/web/src/components/StudyCard.vue", "apps/web/src/utils/format.ts");
        plan.FrontendEslintFiles.Should().Equal("apps/web/src/components/StudyCard.vue", "apps/web/src/utils/format.ts");
        plan.FrontendTypecheckFiles.Should().Equal("apps/web/src/components/StudyCard.vue", "apps/web/src/utils/format.ts");
        plan.RunOpenApi.Should().BeFalse();
        plan.RunApiClients.Should().BeTrue();
    }

    [Fact]
    public void BuildPlan_OpenApiDocChange_EnablesBothOpenApiAndApiClients()
    {
        var harness = new FakeEnvHarness();
        var env = harness.Build();

        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            ["docs/openapi/platform.json"],
            env);

        plan.RunOpenApi.Should().BeTrue();
        plan.RunApiClients.Should().BeTrue();
        plan.RunFrontendChecks.Should().BeFalse();
    }

    [Fact]
    public void BuildPlan_BackendOpenApiContractChange_EnablesOpenApiAndApiClients()
    {
        var harness = new FakeEnvHarness
        {
            BackendOpenApiAffected = true,
        };
        var env = harness.Build();

        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            ["products/folio/Cadence.Products.Folio/Endpoints/FolioEndpoints.cs"],
            env);

        plan.RunOpenApi.Should().BeTrue();
        plan.RunApiClients.Should().BeTrue();
        plan.RunFrontendChecks.Should().BeFalse();
    }

    [Fact]
    public void BuildPlan_AllFlag_EnablesFullSolutionScope()
    {
        var harness = new FakeEnvHarness();
        var env = harness.Build();

        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main", All: true),
            "origin/main",
            [],
            env);

        plan.IsFullScope.Should().BeTrue();
        plan.RunWhitespaceFormat.Should().BeTrue();
        plan.CSharpFormatFiles.Should().BeEmpty();
        plan.ReleaseBuildTargets.Should().Equal(PreflightPlanner.SolutionFile);
        plan.RunFileSizeSentinel.Should().BeTrue();
        plan.RunSecurityAndDeid.Should().BeTrue();
        plan.RunFrontendChecks.Should().BeTrue();
        plan.RunOpenApi.Should().BeTrue();
        plan.RunApiClients.Should().BeTrue();
    }

    [Fact]
    public void Run_ScopedCSharpPlan_ExecutesExpectedCommandsAndSkipsUnrelatedChecks()
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add("packages/cli/src/Commands/PreflightCommand.cs");
        harness.ExistingFiles.Add("packages/cli/src/obj/project.assets.json");
        harness.ExistingFiles.Add("tests/Cadence.ArchitectureTests/obj/project.assets.json");
        harness.CsprojMap["packages/cli/src/Commands/PreflightCommand.cs"] = "packages/cli/src/Cadence.Cli.csproj";

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(options, "origin/main", ["packages/cli/src/Commands/PreflightCommand.cs"], env);

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r => r.Name == "dotnet-format" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "release-build" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "file-size-sentinel" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "security" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "deid" && r.Outcome == PreflightOutcome.Passed);
        results.Where(r => r.Name is "prettier" or "eslint" or "typecheck" or "openapi" or "api-clients")
            .Should().OnlyContain(r => r.Outcome == PreflightOutcome.Skipped);

        harness.Processes.Should().Equal(
            "dotnet format whitespace Cadence.sln --no-restore --verify-no-changes --include packages/cli/src/Commands/PreflightCommand.cs",
            "dotnet build packages/cli/src/Cadence.Cli.csproj -c Release -p:RunAnalyzers=true -p:RunAnalyzersDuringBuild=true --nologo",
            "dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj --nologo --filter FullyQualifiedName~PackageFileSizeSentinelTests");
        harness.Gates.Should().Equal(
            "security --base origin/main",
            "deid --base origin/main");
    }

    [Fact]
    public void BuildPlan_AndRun_EditorConfigWithCSharpFile_FormatsEntireSolutionWithoutInclude()
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add(".editorconfig");
        harness.ExistingFiles.Add("packages/cli/src/Program.cs");
        harness.CsprojMap["packages/cli/src/Program.cs"] = "packages/cli/src/Cadence.Cli.csproj";

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(
            options,
            "origin/main",
            [".editorconfig", "packages/cli/src/Program.cs"],
            env);

        plan.RunWhitespaceFormat.Should().BeTrue();
        plan.FormatEntireSolution.Should().BeTrue();
        plan.CSharpFormatFiles.Should().BeEmpty();
        plan.ReleaseBuildTargets.Should().Equal(PreflightPlanner.SolutionFile);

        var described = PreflightCommand.DescribePlan(plan);
        described.Should().Contain(entry =>
            entry.Name == "dotnet-format" &&
            entry.WillRun &&
            entry.Detail == PreflightPlanner.SolutionFile);

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r =>
            r.Name == "dotnet-format" &&
            r.Outcome == PreflightOutcome.Passed &&
            r.Note == PreflightPlanner.SolutionFile);
        harness.Processes.Should().Contain(
            "dotnet format whitespace Cadence.sln --no-restore --verify-no-changes");
        harness.Processes.Should().NotContain(cmd => cmd.Contains("--include", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildPlan_AndRun_DeletedCSharpFileOnly_SelectsOwningProjectAndSkipsFormat()
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add("packages/cli/src/Cadence.Cli.csproj");
        harness.CsprojMap["packages/cli/src/Services/RemovedHelper.cs"] = "packages/cli/src/Cadence.Cli.csproj";

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(
            options,
            "origin/main",
            ["packages/cli/src/Services/RemovedHelper.cs"],
            env);

        plan.ChangedFiles.Should().Equal("packages/cli/src/Services/RemovedHelper.cs");
        plan.ExistingChangedFiles.Should().BeEmpty();
        plan.RunWhitespaceFormat.Should().BeFalse();
        plan.ReleaseBuildTargets.Should().Equal("packages/cli/src/Cadence.Cli.csproj");

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r => r.Name == "dotnet-format" && r.Outcome == PreflightOutcome.Skipped);
        results.Should().ContainSingle(r => r.Name == "release-build" && r.Outcome == PreflightOutcome.Passed);
        harness.Processes.Should().Contain(
            "dotnet build packages/cli/src/Cadence.Cli.csproj -c Release -p:RunAnalyzers=true -p:RunAnalyzersDuringBuild=true --nologo");
    }

    [Fact]
    public void BuildPlan_AndRun_DeletedOpenApiDocumentOnly_SelectsAndWidensBothContractChecks()
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add("README.md");

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(
            options,
            "origin/main",
            ["docs/openapi/platform.json"],
            env);

        plan.ChangedFiles.Should().Equal("docs/openapi/platform.json");
        plan.ExistingChangedFiles.Should().BeEmpty();
        plan.RunOpenApi.Should().BeTrue();
        plan.OpenApiFullScope.Should().BeTrue();
        plan.RunApiClients.Should().BeTrue();
        plan.ApiClientsFullScope.Should().BeTrue();

        var described = PreflightCommand.DescribePlan(plan);
        described.Should().Contain(e => e.Name == "openapi" && e.WillRun && e.Detail == "all");
        described.Should().Contain(e => e.Name == "api-clients" && e.WillRun && e.Detail == "all");

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r => r.Name == "openapi" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "api-clients" && r.Outcome == PreflightOutcome.Passed);
        harness.Gates.Should().Contain("openapi");
        harness.Gates.Should().Contain("api-clients");
    }

    [Fact]
    public void BuildPlan_AndRun_DeletedOpenApiDocumentWithEditedOtherClientInput_WidensApiClientsToFullScope()
    {
        var harness = new FakeEnvHarness
        {
            ApiClientsPredicate = f =>
                f.StartsWith("docs/openapi/", StringComparison.Ordinal) ||
                f.StartsWith("apps/subject-portal/", StringComparison.Ordinal),
        };
        harness.ExistingFiles.Add("apps/subject-portal/src/api/client.js");

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(
            options,
            "origin/main",
            ["docs/openapi/platform.json", "apps/subject-portal/src/api/client.js"],
            env);

        plan.ChangedFiles.Should().Equal("apps/subject-portal/src/api/client.js", "docs/openapi/platform.json");
        plan.ExistingChangedFiles.Should().Equal("apps/subject-portal/src/api/client.js");
        plan.RunOpenApi.Should().BeTrue();
        plan.OpenApiFullScope.Should().BeTrue();
        plan.RunApiClients.Should().BeTrue();
        plan.ApiClientsFullScope.Should().BeTrue();

        var described = PreflightCommand.DescribePlan(plan);
        described.Should().Contain(e => e.Name == "openapi" && e.WillRun && e.Detail == "all");
        described.Should().Contain(e => e.Name == "api-clients" && e.WillRun && e.Detail == "all");

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r => r.Name == "openapi" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "api-clients" && r.Outcome == PreflightOutcome.Passed);
        harness.Gates.Should().Contain("openapi");
        harness.Gates.Should().Contain("api-clients");
        harness.Gates.Should().NotContain(g => g.StartsWith("api-clients [", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildPlan_AndRun_DeletedClientInputWithEditedOtherClientInput_WidensApiClientsToFullScope()
    {
        var harness = new FakeEnvHarness
        {
            ApiClientsPredicate = f =>
                f.StartsWith("apps/web/", StringComparison.Ordinal) ||
                f.StartsWith("apps/subject-portal/", StringComparison.Ordinal),
        };
        harness.ExistingFiles.Add("apps/subject-portal/src/api/client.js");

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(
            options,
            "origin/main",
            ["apps/web/src/api/removedClient.ts", "apps/subject-portal/src/api/client.js"],
            env);

        plan.RunApiClients.Should().BeTrue();
        plan.ApiClientsFullScope.Should().BeTrue();

        var described = PreflightCommand.DescribePlan(plan);
        described.Should().Contain(e => e.Name == "api-clients" && e.WillRun && e.Detail == "all");

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r => r.Name == "api-clients" && r.Outcome == PreflightOutcome.Passed);
        harness.Gates.Should().Contain("api-clients");
        harness.Gates.Should().NotContain(g => g.StartsWith("api-clients [", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildPlan_AndRun_DeletedTypeScriptFileOnly_WidensTypecheckAndSkipsPrettierEslint()
    {
        var harness = new FakeEnvHarness
        {
            ApiClientsPredicate = f => f.StartsWith("apps/web/", StringComparison.Ordinal),
        };
        harness.ExistingFiles.Add("README.md");

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(
            options,
            "origin/main",
            ["apps/web/src/utils/removed.ts"],
            env);

        plan.RunFrontendChecks.Should().BeTrue();
        plan.FrontendPrettierFiles.Should().BeEmpty();
        plan.FrontendEslintFiles.Should().BeEmpty();
        plan.FrontendTypecheckFiles.Should().BeEmpty();
        plan.TypecheckFullScope.Should().BeTrue();
        plan.RunApiClients.Should().BeTrue();
        plan.ApiClientsFullScope.Should().BeTrue();

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r => r.Name == "prettier" && r.Outcome == PreflightOutcome.Skipped);
        results.Should().ContainSingle(r => r.Name == "eslint" && r.Outcome == PreflightOutcome.Skipped);
        results.Should().ContainSingle(r => r.Name == "typecheck" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "api-clients" && r.Outcome == PreflightOutcome.Passed);
        harness.Gates.Should().Contain("typecheck");
        harness.Gates.Should().Contain("api-clients");
    }

    [Fact]
    public void BuildPlan_DeletedCsproj_WidensReleaseBuildToSolution()
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add("Cadence.sln");

        var env = harness.Build();
        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            ["packages/removed/Removed.csproj"],
            env);

        plan.ReleaseBuildTargets.Should().Equal(PreflightPlanner.SolutionFile);
    }

    [Fact]
    public void ResolveGitDiff_DeletionOnlyDiff_RetainsDeletedPathsAndSelectsProjectAndOpenApiGates()
    {
        string tempRepo = Path.Combine(Path.GetTempPath(), $"cadence-preflight-del-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRepo);
        try
        {
            RunGit(tempRepo, "init", "-b", "main");
            RunGit(tempRepo, "config", "user.email", "test@cadence.invalid");
            RunGit(tempRepo, "config", "user.name", "Cadence Test");

            string projDir = Path.Combine(tempRepo, "src", "Demo");
            string subDir = Path.Combine(projDir, "Models");
            string openApiDir = Path.Combine(tempRepo, "docs", "openapi");
            Directory.CreateDirectory(subDir);
            Directory.CreateDirectory(openApiDir);

            File.WriteAllText(Path.Combine(projDir, "Demo.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
            File.WriteAllText(Path.Combine(subDir, "RemovedType.cs"), "namespace Demo; public sealed class RemovedType { }\n");
            File.WriteAllText(Path.Combine(openApiDir, "demo.json"), "{}\n");

            RunGit(tempRepo, "add", ".");
            RunGit(tempRepo, "commit", "-m", "initial");

            Directory.Delete(subDir, recursive: true);
            File.Delete(Path.Combine(openApiDir, "demo.json"));

            var env = PreflightEnvironment.Create(tempRepo);
            var diff = env.ResolveChangedFiles("HEAD");

            diff.Succeeded.Should().BeTrue();
            diff.ChangedFiles.Should().Contain("src/Demo/Models/RemovedType.cs");
            diff.ChangedFiles.Should().Contain("docs/openapi/demo.json");

            var plan = PreflightPlanner.BuildPlan(new PreflightOptions("HEAD"), diff.EffectiveBaseRef, diff.ChangedFiles, env);

            plan.ReleaseBuildTargets.Should().Equal("src/Demo/Demo.csproj");
            plan.RunWhitespaceFormat.Should().BeFalse();
            plan.RunOpenApi.Should().BeTrue();
            plan.OpenApiFullScope.Should().BeTrue();
            plan.RunApiClients.Should().BeTrue();
            plan.ApiClientsFullScope.Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempRepo))
            {
                Directory.Delete(tempRepo, recursive: true);
            }
        }
    }

    private static void RunGit(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git.");
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, $"git {string.Join(' ', args)} failed: {stderr}");
    }

    [Fact]
    public void Run_WithFailFast_StopsAfterFirstFailure()
    {
        var harness = new FakeEnvHarness();
        harness.ProcessExitCodes["format whitespace"] = 1;
        harness.CsprojMap["packages/cli/src/Program.cs"] = "packages/cli/src/Cadence.Cli.csproj";

        var env = harness.Build();
        var options = new PreflightOptions("origin/main", FailFast: true);
        var plan = PreflightPlanner.BuildPlan(options, "origin/main", ["packages/cli/src/Program.cs"], env);

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle();
        results[0].Name.Should().Be("dotnet-format");
        results[0].Outcome.Should().Be(PreflightOutcome.Failed);
        harness.Gates.Should().BeEmpty();
    }

    [Fact]
    public void Execute_WhenBaseRefCannotBeResolved_FailsClosedWithExitCodeOne()
    {
        var harness = new FakeEnvHarness
        {
            DiffResult = new PreflightDiffResult(false, "origin/missing", [], "Could not resolve base ref 'origin/missing'."),
        };

        int exitCode = PreflightCommand.Execute(new PreflightOptions("origin/missing"), list: false, environment: harness.Build());

        exitCode.Should().Be(1);
        harness.Processes.Should().BeEmpty();
        harness.Gates.Should().BeEmpty();
    }

    [Fact]
    public void Execute_WithListOption_PrintsPlanWithoutRunningChecks()
    {
        var harness = new FakeEnvHarness
        {
            DiffResult = new PreflightDiffResult(true, "origin/main", ["docs/cli.md"]),
        };

        int exitCode = PreflightCommand.Execute(new PreflightOptions("origin/main"), list: true, environment: harness.Build());

        exitCode.Should().Be(0);
        harness.Processes.Should().BeEmpty();
        harness.Gates.Should().BeEmpty();
    }
}
