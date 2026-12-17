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
        public List<(string Gate, string[]? TargetFiles, string? BaseRef, bool ForceTrackedScope, bool IncludeUntracked)> GateCalls { get; } = [];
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
            RunQualityGate = (gate, targetFiles, baseRef, forceTrackedScope, includeUntracked) =>
            {
                GateCalls.Add((gate, targetFiles, baseRef, forceTrackedScope, includeUntracked));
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
        plan.RunFrontendChecks.Should().BeTrue();
        plan.FrontendPrettierFiles.Should().Equal("docs/openapi/platform.json");
        plan.FrontendEslintFiles.Should().BeEmpty();
        plan.FrontendTypecheckFiles.Should().Equal("docs/openapi/platform.json");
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
            "dotnet format whitespace . --folder --verify-no-changes --include packages/cli/src/Commands/PreflightCommand.cs",
            "dotnet build packages/cli/src/Cadence.Cli.csproj -c Release -p:RunAnalyzers=true -p:RunAnalyzersDuringBuild=true --nologo",
            "dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj --nologo -c Release --filter FullyQualifiedName~PackageFileSizeSentinelTests");
        harness.Gates.Should().Equal(
            "security --base origin/main",
            "deid --base origin/main");
        harness.GateCalls.Should().Contain(c =>
            c.Gate == "security" && c.BaseRef == "origin/main" && !c.ForceTrackedScope && c.IncludeUntracked);
        harness.GateCalls.Should().Contain(c =>
            c.Gate == "deid" && c.BaseRef == "origin/main" && !c.ForceTrackedScope && c.IncludeUntracked);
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
        harness.Processes.Should().Contain(cmd =>
            cmd.StartsWith("dotnet format whitespace . --folder --verify-no-changes --exclude ", StringComparison.Ordinal) &&
            cmd.Contains("**/bin/**", StringComparison.Ordinal) &&
            cmd.Contains("**/obj/**", StringComparison.Ordinal) &&
            cmd.Contains("**/node_modules/**", StringComparison.Ordinal));
        harness.Processes.Should().Contain(
            "dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj --nologo -c Release --filter FullyQualifiedName~PackageFileSizeSentinelTests --no-build");
        harness.Processes.Should().NotContain(cmd => cmd.Contains("--include", StringComparison.Ordinal));
        harness.Processes.Should().NotContain(cmd => cmd.Contains("--no-restore", StringComparison.Ordinal));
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
        harness.ExistingFiles.Add("Cadence.slnx");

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
            const string slnx = """
                <Solution>
                  <Project Path="src/Shared/ProjectA.csproj" />
                  <Project Path="src/Shared/ProjectB.csproj" />
                </Solution>
                """;

            File.WriteAllText(Path.Combine(tempRepo, "Cadence.slnx"), slnx + "\n");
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
                RunQualityGate = static (_, _, _, _, _) => 0,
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
                RunQualityGate = static (_, _, _, _, _) => 0,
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

    [Fact]
    public void BuildPlan_AndRun_MarkdownOnlyChange_SchedulesPrettierOnly()
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add("docs/cli.md");

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(options, "origin/main", ["docs/cli.md"], env);

        plan.RunFrontendChecks.Should().BeTrue();
        plan.FrontendPrettierFiles.Should().Equal("docs/cli.md");
        plan.FrontendEslintFiles.Should().BeEmpty();
        plan.FrontendTypecheckFiles.Should().BeEmpty();
        plan.TypecheckFullScope.Should().BeFalse();

        var described = PreflightCommand.DescribePlan(plan);
        described.Should().Contain(e => e.Name == "prettier" && e.WillRun && e.Detail == "1 file(s)");
        described.Should().Contain(e => e.Name == "eslint" && !e.WillRun);
        described.Should().Contain(e => e.Name == "typecheck" && !e.WillRun);

        var results = PreflightRunner.Run(plan, options, env);
        results.Should().ContainSingle(r => r.Name == "prettier" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "eslint" && r.Outcome == PreflightOutcome.Skipped);
        results.Should().ContainSingle(r => r.Name == "typecheck" && r.Outcome == PreflightOutcome.Skipped);
        harness.Gates.Should().Contain("prettier [docs/cli.md]");
        harness.Gates.Should().NotContain(g => g.StartsWith("eslint", StringComparison.Ordinal));
        harness.Gates.Should().NotContain(g => g.StartsWith("typecheck", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildPlan_AndRun_CssOnlyChange_SchedulesPrettierAndEslintOnly()
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add("apps/web/src/styles/theme.css");

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(options, "origin/main", ["apps/web/src/styles/theme.css"], env);

        plan.RunFrontendChecks.Should().BeTrue();
        plan.FrontendPrettierFiles.Should().Equal("apps/web/src/styles/theme.css");
        plan.FrontendEslintFiles.Should().Equal("apps/web/src/styles/theme.css");
        plan.FrontendTypecheckFiles.Should().BeEmpty();
        plan.TypecheckFullScope.Should().BeFalse();

        var results = PreflightRunner.Run(plan, options, env);
        results.Should().ContainSingle(r => r.Name == "prettier" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "eslint" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "typecheck" && r.Outcome == PreflightOutcome.Skipped);
        harness.Gates.Should().Contain("prettier [apps/web/src/styles/theme.css]");
        harness.Gates.Should().Contain("eslint [apps/web/src/styles/theme.css]");
        harness.Gates.Should().NotContain(g => g.StartsWith("typecheck", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("package.json")]
    [InlineData("pnpm-workspace.yaml")]
    [InlineData(".github/workflows/ci.yml")]
    public void BuildPlan_AndRun_JsonOrYamlChange_SchedulesPrettierAndTypecheckOnly(string changedPath)
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add(changedPath);

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(options, "origin/main", [changedPath], env);

        plan.RunFrontendChecks.Should().BeTrue();
        plan.FrontendPrettierFiles.Should().Equal(changedPath);
        plan.FrontendEslintFiles.Should().BeEmpty();
        plan.FrontendTypecheckFiles.Should().Equal(changedPath);
        plan.TypecheckFullScope.Should().BeFalse();

        var results = PreflightRunner.Run(plan, options, env);
        results.Should().ContainSingle(r => r.Name == "prettier" && r.Outcome == PreflightOutcome.Passed);
        results.Should().ContainSingle(r => r.Name == "eslint" && r.Outcome == PreflightOutcome.Skipped);
        results.Should().ContainSingle(r => r.Name == "typecheck" && r.Outcome == PreflightOutcome.Passed);
        harness.Gates.Should().Contain($"prettier [{changedPath}]");
        harness.Gates.Should().Contain($"typecheck [{changedPath}]");
        harness.Gates.Should().NotContain(g => g.StartsWith("eslint", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("apps/web/tsconfig.removed.json")]
    [InlineData("config/removed.yaml")]
    public void BuildPlan_AndRun_DeletedJsonOrYamlFile_WidensTypecheckAndSkipsPrettierAndEslint(string deletedPath)
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add("README.md");

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(options, "origin/main", [deletedPath], env);

        plan.RunFrontendChecks.Should().BeTrue();
        plan.FrontendPrettierFiles.Should().BeEmpty();
        plan.FrontendEslintFiles.Should().BeEmpty();
        plan.FrontendTypecheckFiles.Should().BeEmpty();
        plan.TypecheckFullScope.Should().BeTrue();

        var results = PreflightRunner.Run(plan, options, env);
        results.Should().ContainSingle(r => r.Name == "prettier" && r.Outcome == PreflightOutcome.Skipped);
        results.Should().ContainSingle(r => r.Name == "eslint" && r.Outcome == PreflightOutcome.Skipped);
        results.Should().ContainSingle(r => r.Name == "typecheck" && r.Outcome == PreflightOutcome.Passed);
        harness.Gates.Should().Contain("typecheck");
    }

    [Theory]
    [InlineData("BannedSymbols.txt")]
    [InlineData("NuGet.Config")]
    public void BuildPlan_GlobalMsBuildInputs_PromoteFormatAndReleaseBuildToSolution(string globalFile)
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add(globalFile);

        var env = harness.Build();
        var plan = PreflightPlanner.BuildPlan(
            new PreflightOptions("origin/main"),
            "origin/main",
            [globalFile],
            env);

        plan.RunWhitespaceFormat.Should().BeTrue();
        plan.FormatEntireSolution.Should().BeTrue();
        plan.CSharpFormatFiles.Should().BeEmpty();
        plan.ReleaseBuildTargets.Should().Equal(PreflightPlanner.SolutionFile);
    }

    [Fact]
    public void DescribePlan_AndRun_AllFlag_UsesFullTrackedScopeForSecurityAndDeid_AndReusesReleaseBuild()
    {
        var harness = new FakeEnvHarness();
        var env = harness.Build();
        var options = new PreflightOptions("origin/main", All: true);
        var plan = PreflightPlanner.BuildPlan(options, "origin/main", [], env);

        var described = PreflightCommand.DescribePlan(plan);
        described.Should().Contain(e => e.Name == "security" && e.WillRun && e.Detail == "all");
        described.Should().Contain(e => e.Name == "deid" && e.WillRun && e.Detail == "all");

        var results = PreflightRunner.Run(plan, options, env);
        results.Should().OnlyContain(r => r.Outcome == PreflightOutcome.Passed);

        harness.Processes.Should().HaveCount(3);
        harness.Processes[0].Should().StartWith("dotnet format whitespace . --folder --verify-no-changes --exclude ");
        harness.Processes[0].Should().Contain("**/bin/**");
        harness.Processes[0].Should().Contain("**/obj/**");
        harness.Processes[0].Should().Contain("**/node_modules/**");
        harness.Processes[1].Should().Be("dotnet build Cadence.slnx -c Release -p:RunAnalyzers=true -p:RunAnalyzersDuringBuild=true --nologo");
        harness.Processes[2].Should().Be("dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj --nologo -c Release --filter FullyQualifiedName~PackageFileSizeSentinelTests --no-build");

        harness.GateCalls.Should().Contain(c =>
            c.Gate == "security" && c.TargetFiles == null && c.BaseRef == null && c.ForceTrackedScope && !c.IncludeUntracked);
        harness.GateCalls.Should().Contain(c =>
            c.Gate == "deid" && c.TargetFiles == null && c.BaseRef == null && c.ForceTrackedScope && !c.IncludeUntracked);
    }

    [Fact]
    public void Run_ScopedArchitectureTestsTarget_ReusesReleaseBuildWithNoBuild()
    {
        var harness = new FakeEnvHarness();
        harness.ExistingFiles.Add("tests/Cadence.ArchitectureTests/Architecture/PackageFileSizeSentinelTests.cs");
        harness.CsprojMap["tests/Cadence.ArchitectureTests/Architecture/PackageFileSizeSentinelTests.cs"] =
            PreflightPlanner.ArchitectureTestsProject;

        var env = harness.Build();
        var options = new PreflightOptions("origin/main");
        var plan = PreflightPlanner.BuildPlan(
            options,
            "origin/main",
            ["tests/Cadence.ArchitectureTests/Architecture/PackageFileSizeSentinelTests.cs"],
            env);

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r => r.Name == "file-size-sentinel" && r.Outcome == PreflightOutcome.Passed);
        harness.Processes.Should().Contain(
            "dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj --nologo -c Release --filter FullyQualifiedName~PackageFileSizeSentinelTests --no-build");
    }

    [Fact]
    public void Run_WhenReleaseBuildFailsWithoutFailFast_DoesNotPassNoBuildToFileSizeSentinel()
    {
        var harness = new FakeEnvHarness();
        harness.ProcessExitCodes["dotnet build"] = 1;

        var env = harness.Build();
        var options = new PreflightOptions("origin/main", All: true, FailFast: false);
        var plan = PreflightPlanner.BuildPlan(options, "origin/main", [], env);

        var results = PreflightRunner.Run(plan, options, env);

        results.Should().ContainSingle(r => r.Name == "release-build" && r.Outcome == PreflightOutcome.Failed);
        results.Should().ContainSingle(r => r.Name == "file-size-sentinel" && r.Outcome == PreflightOutcome.Passed);
        harness.Processes.Should().Contain(
            "dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj --nologo -c Release --filter FullyQualifiedName~PackageFileSizeSentinelTests");
        harness.Processes.Should().NotContain(cmd => cmd.Contains("--no-build", StringComparison.Ordinal));
    }

    [Fact]
    public void Run_CleanCheckoutWithoutProjectAssets_FolderWhitespaceFormatPasses()
    {
        string tempRepo = Path.Combine(Path.GetTempPath(), $"cadence-preflight-cleanfmt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRepo);
        try
        {
            RunGit(tempRepo, "init", "-b", "main");
            RunGit(tempRepo, "config", "user.email", "test@cadence.invalid");
            RunGit(tempRepo, "config", "user.name", "Cadence Test");

            string srcDir = Path.Combine(tempRepo, "src", "Demo");
            Directory.CreateDirectory(srcDir);
            File.WriteAllText(
                Path.Combine(srcDir, "Demo.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>\n");
            File.WriteAllText(
                Path.Combine(srcDir, "Clean.cs"),
                "namespace Demo;\n\npublic sealed class Clean\n{\n    public int Value => 1;\n}\n");

            RunGit(tempRepo, "add", ".");
            RunGit(tempRepo, "commit", "-m", "initial");

            // Modify Clean.cs without ever running dotnet restore (no obj/project.assets.json).
            File.WriteAllText(
                Path.Combine(srcDir, "Clean.cs"),
                "namespace Demo;\n\npublic sealed class Clean\n{\n    public int Value => 2;\n}\n");

            Directory.Exists(Path.Combine(srcDir, "obj")).Should().BeFalse();

            var realEnv = PreflightEnvironment.Create(tempRepo);
            var diff = realEnv.ResolveChangedFiles("HEAD");
            diff.Succeeded.Should().BeTrue();

            var options = new PreflightOptions("HEAD", FailFast: true);
            var plan = PreflightPlanner.BuildPlan(options, diff.EffectiveBaseRef, diff.ChangedFiles, realEnv);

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
                    args.Count > 0 && string.Equals(args[0], "format", StringComparison.Ordinal)
                        ? realEnv.RunProcess(fileName, args)
                        : 0,
                RunQualityGate = static (_, _, _, _, _) => 0,
            };

            var results = PreflightRunner.Run(plan, options, runEnv);
            results.Should().ContainSingle(r => r.Name == "dotnet-format" && r.Outcome == PreflightOutcome.Passed);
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
    public void Run_RealGitRepo_ScopedRunScansUntrackedFiles_AndAllScansTrackedFilesOnFeatureBranch()
    {
        string tempRepo = Path.Combine(Path.GetTempPath(), $"cadence-preflight-secdeid-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRepo);
        try
        {
            RunGit(tempRepo, "init", "-b", "main");
            RunGit(tempRepo, "config", "user.email", "test@cadence.invalid");
            RunGit(tempRepo, "config", "user.name", "Cadence Test");

            string baselinesDir = Path.Combine(tempRepo, "baselines", "secrets");
            string srcDir = Path.Combine(tempRepo, "src");
            Directory.CreateDirectory(baselinesDir);
            Directory.CreateDirectory(srcDir);

            File.WriteAllText(Path.Combine(baselinesDir, "config.json"), """{"version":"1.5.0","plugins_used":[],"filters_used":[]}""" + "\n");
            // Commit a file containing a synthetic SSN on main (pre-existing tracked file).
            string trackedPhiPath = Path.Combine(srcDir, "LegacyNotes.txt");
            File.WriteAllText(trackedPhiPath, "Patient SSN: " + "123-" + "45-6789\n");

            RunGit(tempRepo, "add", ".");
            RunGit(tempRepo, "commit", "-m", "initial");

            // Create a feature branch with a clean committed change.
            RunGit(tempRepo, "checkout", "-b", "feature/preflight-scope");
            File.WriteAllText(Path.Combine(srcDir, "CleanFeature.txt"), "All clear.\n");
            RunGit(tempRepo, "add", ".");
            RunGit(tempRepo, "commit", "-m", "clean feature commit");

            // Add an untracked file containing a synthetic AWS access key and SSN.
            string untrackedPath = Path.Combine(srcDir, "UntrackedLeak.txt");
            File.WriteAllText(
                untrackedPath,
                "AWS_KEY=" + "AKIA" + "IOSFODNN7EXAMPLE\nPatient SSN: " + "987-" + "65-4321\n");

            var realEnv = PreflightEnvironment.Create(tempRepo);
            var gateOnlyEnv = new PreflightEnvironment
            {
                RepoRoot = realEnv.RepoRoot,
                ResolveChangedFiles = realEnv.ResolveChangedFiles,
                FindNearestCsprojs = realEnv.FindNearestCsprojs,
                FindReverseDependentProjects = realEnv.FindReverseDependentProjects,
                AffectsBackendOpenApi = static _ => false,
                AffectsApiClients = static _ => false,
                FileExists = realEnv.FileExists,
                RunProcess = static (_, _) => 0,
                RunQualityGate = realEnv.RunQualityGate,
            };

            // 1. Scoped run against main must catch the untracked file in both security and deid.
            var scopedOptions = new PreflightOptions("main");
            var diff = gateOnlyEnv.ResolveChangedFiles("main");
            diff.Succeeded.Should().BeTrue();
            var scopedPlan = PreflightPlanner.BuildPlan(scopedOptions, diff.EffectiveBaseRef, diff.ChangedFiles, gateOnlyEnv);
            var scopedResults = PreflightRunner.Run(scopedPlan, scopedOptions, gateOnlyEnv);

            scopedResults.Should().ContainSingle(r => r.Name == "security" && r.Outcome == PreflightOutcome.Failed);
            scopedResults.Should().ContainSingle(r => r.Name == "deid" && r.Outcome == PreflightOutcome.Failed);

            // 2. Remove the untracked file; scoped run now passes, while --all still catches the pre-existing tracked PHI on main.
            File.Delete(untrackedPath);

            var cleanDiff = gateOnlyEnv.ResolveChangedFiles("main");
            var cleanScopedPlan = PreflightPlanner.BuildPlan(scopedOptions, cleanDiff.EffectiveBaseRef, cleanDiff.ChangedFiles, gateOnlyEnv);
            var cleanScopedResults = PreflightRunner.Run(cleanScopedPlan, scopedOptions, gateOnlyEnv);
            cleanScopedResults.Should().ContainSingle(r => r.Name == "deid" && r.Outcome == PreflightOutcome.Passed);

            var allOptions = new PreflightOptions("main", All: true);
            var allPlan = PreflightPlanner.BuildPlan(allOptions, "main", [], gateOnlyEnv);
            var allResults = PreflightRunner.Run(allPlan, allOptions, gateOnlyEnv);
            allResults.Should().ContainSingle(r => r.Name == "deid" && r.Outcome == PreflightOutcome.Failed);
        }
        finally
        {
            if (Directory.Exists(tempRepo))
            {
                Directory.Delete(tempRepo, recursive: true);
            }
        }
    }
}
