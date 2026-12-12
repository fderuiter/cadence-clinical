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
        public Dictionary<string, IReadOnlyList<string>> MultiCsprojMap { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, IReadOnlyList<string>> ReverseDependentsMap { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ExistingFiles { get; } = new(StringComparer.Ordinal);
        public bool BackendOpenApiAffected { get; set; }
        public Func<string, bool> ApiClientsPredicate { get; set; } = static _ => false;
        public PreflightDiffResult DiffResult { get; set; } = new(true, "origin/main", []);

        public PreflightEnvironment Build() => new()
        {
            RepoRoot = "/repo",
            ResolveChangedFiles = _ => DiffResult,
            FindNearestCsprojs = file =>
            {
                if (MultiCsprojMap.TryGetValue(file, out var multiple))
                {
                    return multiple;
                }

                string? single = CsprojMap.GetValueOrDefault(file);
                return string.IsNullOrWhiteSpace(single) ? [] : [single];
            },
            FindReverseDependentProjects = seeds =>
            {
                var expanded = new SortedSet<string>(StringComparer.Ordinal);
                foreach (string seed in seeds)
                {
                    if (ReverseDependentsMap.TryGetValue(seed, out var dependents))
                    {
                        foreach (string dependent in dependents)
                        {
                            expanded.Add(dependent);
                        }
                    }
                }

                return [.. expanded];
            },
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
        harness.CsprojMap["products/folio/Cadence.Products.Folio/Endpoints/FolioEndpoints.cs"] =
            "products/folio/Cadence.Products.Folio/Cadence.Products.Folio.csproj";
        var env = harness.Build();
        var options = new PreflightOptions("origin/main");

        var plan = PreflightPlanner.BuildPlan(
            options,
            "origin/main",
            ["products/folio/Cadence.Products.Folio/Endpoints/FolioEndpoints.cs"],
            env);

        plan.RunOpenApi.Should().BeTrue();
        plan.RunApiClients.Should().BeTrue();
        plan.ApiClientsFullScope.Should().BeTrue();
        plan.RunFrontendChecks.Should().BeFalse();

        var described = PreflightCommand.DescribePlan(plan);
        described.Should().Contain(e => e.Name == "api-clients" && e.WillRun && e.Detail == "all");

        var results = PreflightRunner.Run(plan, options, env);
        results.Should().ContainSingle(r => r.Name == "api-clients" && r.Outcome == PreflightOutcome.Passed);
        harness.Gates.Should().Contain("api-clients");
        harness.Gates.Should().NotContain(g => g.StartsWith("api-clients [", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildPlan_AndRun_BackendOpenApiContractChangeWithOtherClientInput_PreservesFullApiClientsScope()
    {
        var harness = new FakeEnvHarness
        {
            BackendOpenApiAffected = true,
            ApiClientsPredicate = f => f.StartsWith("apps/subject-portal/", StringComparison.Ordinal),
        };
        harness.ExistingFiles.Add("products/folio/Cadence.Products.Folio/Endpoints/FolioEndpoints.cs");
        harness.ExistingFiles.Add("apps/subject-portal/src/api/client.js");
        harness.CsprojMap["products/folio/Cadence.Products.Folio/Endpoints/FolioEndpoints.cs"] =
            "products/folio/Cadence.Products.Folio/Cadence.Products.Folio.csproj";

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");

        var plan = PreflightPlanner.BuildPlan(
            options,
            "origin/main",
            [
                "products/folio/Cadence.Products.Folio/Endpoints/FolioEndpoints.cs",
                "apps/subject-portal/src/api/client.js",
            ],
            env);

        plan.RunOpenApi.Should().BeTrue();
        plan.RunApiClients.Should().BeTrue();
        plan.ApiClientsFullScope.Should().BeTrue();

        var described = PreflightCommand.DescribePlan(plan);
        described.Should().Contain(e => e.Name == "api-clients" && e.WillRun && e.Detail == "all");

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r => r.Name == "openapi" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "api-clients" && r.Outcome == PreflightOutcome.Passed);
        harness.Gates.Should().Contain("api-clients");
        harness.Gates.Should().NotContain(g => g.StartsWith("api-clients [", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildPlan_AmbiguousSiblingProjects_SelectsAllSiblingProjectsAndPreservesOtherTargets()
    {
        var harness = new FakeEnvHarness();
        harness.MultiCsprojMap["src/Shared/SharedModel.cs"] =
            ["src/Shared/ProjectA.csproj", "src/Shared/ProjectB.csproj"];
        harness.CsprojMap["src/Other/OtherService.cs"] = "src/Other/Other.csproj";

        var env = harness.Build();
        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            ["src/Shared/SharedModel.cs", "src/Other/OtherService.cs"],
            env);

        plan.ReleaseBuildTargets.Should().Equal(
            "src/Other/Other.csproj",
            "src/Shared/ProjectA.csproj",
            "src/Shared/ProjectB.csproj");
    }

    [Fact]
    public void BuildPlan_UnownedCSharpFile_FallsBackToSolutionReleaseBuild()
    {
        var harness = new FakeEnvHarness();
        harness.CsprojMap["src/Other/OtherService.cs"] = "src/Other/Other.csproj";

        var env = harness.Build();
        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            ["shared/LinkedHelper.cs", "src/Other/OtherService.cs"],
            env);

        plan.ReleaseBuildTargets.Should().Equal(PreflightPlanner.SolutionFile);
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

    [Fact]
    public void Execute_TwoSiblingProjectsInSameDirectory_SchedulesBothInListAndFailsOnCompileError()
    {
        string tempRepo = Path.Combine(Path.GetTempPath(), $"cadence-preflight-sibling-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRepo);
        try
        {
            RunGit(tempRepo, "init", "-b", "main");
            RunGit(tempRepo, "config", "user.email", "test@cadence.invalid");
            RunGit(tempRepo, "config", "user.name", "Cadence Test");

            string sharedDir = Path.Combine(tempRepo, "src", "Shared");
            Directory.CreateDirectory(sharedDir);

            const string projectA = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <ImplicitUsings>disable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <BaseIntermediateOutputPath>obj/ProjectA/</BaseIntermediateOutputPath>
                    <OutputPath>bin/ProjectA/</OutputPath>
                  </PropertyGroup>
                </Project>
                """;
            const string projectB = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <ImplicitUsings>disable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <DefineConstants>PROJECT_B</DefineConstants>
                    <BaseIntermediateOutputPath>obj/ProjectB/</BaseIntermediateOutputPath>
                    <OutputPath>bin/ProjectB/</OutputPath>
                  </PropertyGroup>
                </Project>
                """;
            const string sln = """
                Microsoft Visual Studio Solution File, Format Version 12.00
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "ProjectA", "src\Shared\ProjectA.csproj", "{11111111-1111-1111-1111-111111111111}"
                EndProject
                Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "ProjectB", "src\Shared\ProjectB.csproj", "{22222222-2222-2222-2222-222222222222}"
                EndProject
                """;

            File.WriteAllText(Path.Combine(tempRepo, "Cadence.sln"), sln + "\n");
            File.WriteAllText(Path.Combine(sharedDir, "ProjectA.csproj"), projectA + "\n");
            File.WriteAllText(Path.Combine(sharedDir, "ProjectB.csproj"), projectB + "\n");
            File.WriteAllText(Path.Combine(sharedDir, "SharedModel.cs"), "namespace Shared;\npublic sealed class SharedModel { }\n");

            RunGit(tempRepo, "add", ".");
            RunGit(tempRepo, "commit", "-m", "initial");

            // Introduce a compilation error that only triggers in ProjectB.
            File.WriteAllText(
                Path.Combine(sharedDir, "SharedModel.cs"),
                "namespace Shared;\npublic sealed class SharedModel\n{\n#if PROJECT_B\n    public UnknownType Broken { get; set; }\n#endif\n}\n");

            var realEnv = PreflightEnvironment.Create(tempRepo);
            var diff = realEnv.ResolveChangedFiles("HEAD");

            diff.Succeeded.Should().BeTrue();
            diff.ChangedFiles.Should().Equal("src/Shared/SharedModel.cs");

            var options = new PreflightOptions("HEAD", FailFast: true);
            var plan = PreflightPlanner.BuildPlan(options, diff.EffectiveBaseRef, diff.ChangedFiles, realEnv);

            plan.ReleaseBuildTargets.Should().Equal("src/Shared/ProjectA.csproj", "src/Shared/ProjectB.csproj");

            var described = PreflightCommand.DescribePlan(plan);
            described.Should().Contain(e =>
                e.Name == "release-build" &&
                e.WillRun &&
                e.Detail == "src/Shared/ProjectA.csproj, src/Shared/ProjectB.csproj");

            var runEnv = new PreflightEnvironment
            {
                RepoRoot = realEnv.RepoRoot,
                ResolveChangedFiles = realEnv.ResolveChangedFiles,
                FindNearestCsprojs = realEnv.FindNearestCsprojs,
                AffectsBackendOpenApi = static _ => false,
                AffectsApiClients = static _ => false,
                FileExists = realEnv.FileExists,
                RunProcess = (fileName, args) =>
                    args.Count > 0 && string.Equals(args[0], "build", StringComparison.Ordinal)
                        ? realEnv.RunProcess(fileName, args)
                        : 0,
                RunQualityGate = static (_, _, _) => 0,
            };

            var results = PreflightRunner.Run(plan, options, runEnv);
            results.Should().ContainSingle(r =>
                r.Name == "release-build" &&
                r.Outcome == PreflightOutcome.Failed &&
                r.Note.Contains("src/Shared/ProjectB.csproj", StringComparison.Ordinal));

            int exitCode = PreflightCommand.Execute(options, list: false, environment: runEnv);
            exitCode.Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(tempRepo))
            {
                Directory.Delete(tempRepo, recursive: true);
            }
        }
    }

    [Fact]
    public void BuildPlan_SharedLibraryChange_ExpandsReleaseBuildToReverseDependents()
    {
        var harness = new FakeEnvHarness();
        harness.CsprojMap["packages/tooling_core/src/Services/Example.cs"] =
            "packages/tooling_core/src/Cadence.ToolingCore.csproj";
        harness.ReverseDependentsMap["packages/tooling_core/src/Cadence.ToolingCore.csproj"] =
        [
            "packages/cli/src/Cadence.Cli.csproj",
            "tests/Cadence.UnitTests/Cadence.UnitTests.csproj",
        ];

        var env = harness.Build();
        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            ["packages/tooling_core/src/Services/Example.cs"],
            env);

        plan.ReleaseBuildTargets.Should().Equal(
            "packages/cli/src/Cadence.Cli.csproj",
            "packages/tooling_core/src/Cadence.ToolingCore.csproj",
            "tests/Cadence.UnitTests/Cadence.UnitTests.csproj");
    }

    [Fact]
    public void BuildPlan_WideSharedLibraryChangeExceedingThreshold_PromotesReleaseBuildToCadenceSln()
    {
        var harness = new FakeEnvHarness();
        harness.CsprojMap["platform/kernel/Cadence.Kernel.Abstractions/ITenant.cs"] =
            "platform/kernel/Cadence.Kernel.Abstractions/Cadence.Kernel.Abstractions.csproj";
        harness.ReverseDependentsMap["platform/kernel/Cadence.Kernel.Abstractions/Cadence.Kernel.Abstractions.csproj"] =
            Enumerable.Range(1, PreflightPlanner.MaxScopedReleaseBuildProjects)
                .Select(i => $"apps/svc{i}/src/Cadence.Svc{i}.csproj")
                .ToList();

        var env = harness.Build();
        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            ["platform/kernel/Cadence.Kernel.Abstractions/ITenant.cs"],
            env);

        plan.ReleaseBuildTargets.Should().Equal(PreflightPlanner.SolutionFile);
    }

    [Fact]
    public void Execute_SharedLibrarySignatureChange_BuildsReverseDependentAndFailsOnDownstreamCompileError()
    {
        string tempRepo = Path.Combine(Path.GetTempPath(), $"cadence-preflight-revdeps-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRepo);
        try
        {
            RunGit(tempRepo, "init");
            RunGit(tempRepo, "config", "user.email", "test@cadence.local");
            RunGit(tempRepo, "config", "user.name", "Test");

            string libDir = Path.Combine(tempRepo, "src", "Lib");
            string midDir = Path.Combine(tempRepo, "src", "Mid");
            string appDir = Path.Combine(tempRepo, "src", "App");
            Directory.CreateDirectory(libDir);
            Directory.CreateDirectory(midDir);
            Directory.CreateDirectory(appDir);

            File.WriteAllText(
                Path.Combine(libDir, "Lib.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(
                Path.Combine(libDir, "Greeter.cs"),
                "namespace Lib;\npublic static class Greeter\n{\n    public static string Hello(string name) => $\"Hello, {name}\";\n}\n");

            File.WriteAllText(
                Path.Combine(midDir, "Mid.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="../Lib/Lib.csproj" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(
                Path.Combine(midDir, "Wrapper.cs"),
                "namespace Mid;\npublic static class Wrapper\n{\n    public static string Greet(string name) => Lib.Greeter.Hello(name);\n}\n");

            File.WriteAllText(
                Path.Combine(appDir, "App.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="../Mid/Mid.csproj" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(
                Path.Combine(appDir, "Consumer.cs"),
                "namespace App;\npublic static class Consumer\n{\n    public static string Run() => Mid.Wrapper.Greet(\"world\");\n}\n");

            RunGit(tempRepo, "add", ".");
            RunGit(tempRepo, "commit", "-m", "initial");

            // Break Greeter.Hello's signature in Lib only: Lib compiles clean on its own, while Mid/App fail.
            File.WriteAllText(
                Path.Combine(libDir, "Greeter.cs"),
                "namespace Lib;\npublic static class Greeter\n{\n    public static string Hello(string name, int count) => $\"{count}:{name}\";\n}\n");

            var realEnv = PreflightEnvironment.Create(tempRepo);
            var diff = realEnv.ResolveChangedFiles("HEAD");

            diff.Succeeded.Should().BeTrue();
            diff.ChangedFiles.Should().Equal("src/Lib/Greeter.cs");

            var options = new PreflightOptions("HEAD", FailFast: true);
            var plan = PreflightPlanner.BuildPlan(options, diff.EffectiveBaseRef, diff.ChangedFiles, realEnv);

            plan.ReleaseBuildTargets.Should().Equal("src/App/App.csproj", "src/Lib/Lib.csproj", "src/Mid/Mid.csproj");

            var described = PreflightCommand.DescribePlan(plan);
            described.Should().Contain(e =>
                e.Name == "release-build" &&
                e.WillRun &&
                e.Detail == "src/App/App.csproj, src/Lib/Lib.csproj, src/Mid/Mid.csproj");

            var runEnv = new PreflightEnvironment
            {
                RepoRoot = realEnv.RepoRoot,
                ResolveChangedFiles = realEnv.ResolveChangedFiles,
                FindNearestCsprojs = realEnv.FindNearestCsprojs,
                FindReverseDependentProjects = realEnv.FindReverseDependentProjects,
                AffectsBackendOpenApi = static _ => false,
                AffectsApiClients = static _ => false,
                FileExists = realEnv.FileExists,
                RunProcess = (fileName, args) =>
                    args.Count > 0 && string.Equals(args[0], "build", StringComparison.Ordinal)
                        ? realEnv.RunProcess(fileName, args)
                        : 0,
                RunQualityGate = static (_, _, _) => 0,
            };

            int exitCode = PreflightCommand.Execute(options, list: false, environment: runEnv);
            exitCode.Should().Be(1);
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
