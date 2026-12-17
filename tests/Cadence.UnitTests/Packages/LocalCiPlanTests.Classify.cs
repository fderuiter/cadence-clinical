using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Cadence.Cli.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public partial class LocalCiPlanTests
{
    [Fact]
    public void ClassifyRouting_EnforcesWorkflowsDotnetFrontendAndContainerMatrixParity()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (string ciPipelinePath in new[]
        {
            ".github/workflows/ci.yml",
            ".github/actions/setup-dotnet/action.yml",
            ".github/actions/docker-buildx-cached/action.yml",
        })
        {
            var ciPipelineResult = RunClassifyScript(ciPipelinePath);
            ciPipelineResult["ci_pipeline"].Should().Be("true", $"'{ciPipelinePath}' must trigger CI_PIPELINE=true");
            ciPipelineResult["workflows"].Should().Be("true", $"'{ciPipelinePath}' must trigger WORKFLOWS=true");
        }

        foreach (string auxiliaryWorkflowPath in new[]
        {
            ".github/CODEOWNERS",
            ".github/dependabot.yml",
            ".github/workflows/codeql.yml",
            ".github/workflows/conflict-check.yml",
            ".github/workflows/cancel-closed-pr-ci.yml",
            ".github/rulesets/main-branch.json",
        })
        {
            var auxiliaryResult = RunClassifyScript(auxiliaryWorkflowPath);
            auxiliaryResult["workflows"].Should().Be("true", $"'{auxiliaryWorkflowPath}' must trigger WORKFLOWS=true");
            auxiliaryResult["ci_pipeline"].Should().Be("false", $"'{auxiliaryWorkflowPath}' is an auxiliary .github path and must keep CI_PIPELINE=false");
        }

        var compose = RunClassifyScript("docker/docker-compose.yml");
        compose["dotnet"].Should().Be("true", "docker/docker-compose.yml must trigger DOTNET=true for PostgresVersionPinTests");

        var schemaDoc = RunClassifyScript("docs/schema/folio.md");
        schemaDoc["dotnet"].Should().Be("true", "docs/schema/* must trigger DOTNET=true for schema-doc");

        foreach (string frontendPath in new[]
        {
            "docs/.vitepress/config.mjs",
            "docs/.vitepress/navigation.test.mjs",
            "scripts/build-docs.js",
            "scripts/generate-parity-views.mjs",
            "scripts/stitch-sync.mjs",
        })
        {
            var frontendResult = RunClassifyScript(frontendPath);
            frontendResult["frontend"].Should().Be("true", $"'{frontendPath}' must trigger FRONTEND=true so unit-tests runs vitest.config.mjs");
        }

        var beaconContracts = RunClassifyScript("products/beacon/Cadence.Beacon.Edge.Contracts/Dto.cs");
        beaconContracts["container_scan"].Should().Be("true");
        ExtractMatrixTargets(beaconContracts["container_matrix"]).Should().Contain("platform-host")
            .And.Contain("beacon-portal");

        var bannedSymbolsHttp = RunClassifyScript("tests/architecture/BannedSymbols.Http.txt");
        bannedSymbolsHttp["container_scan"].Should().Be("true");
        ExtractMatrixTargets(bannedSymbolsHttp["container_matrix"]).Should().Contain(["gateway", "platform-host", "beacon-portal", "kernel-api"]);

        var dotnetTools = RunClassifyScript(".config/dotnet-tools.json");
        dotnetTools["container_scan"].Should().Be("true");
        ExtractMatrixTargets(dotnetTools["container_matrix"]).Should().Contain(["gateway", "platform-host", "beacon-portal", "kernel-api"]);

        foreach (string nonContainerDependencyPath in new[]
        {
            "pnpm-lock.yaml",
            "package.json",
            ".github/workflows/conflict-check.yml",
            ".github/dependabot.yml",
            "docker/docker-compose.yml",
            "docker/docker-compose.tls.yml",
            "docker/cadence-realm.json",
            "docker/nginx/default.conf",
            "packages/cli/src/Services/CiPlan.cs",
        })
        {
            var nonContainerResult = RunClassifyScript(nonContainerDependencyPath);
            nonContainerResult["container_scan"].Should().Be("false", $"'{nonContainerDependencyPath}' does not affect container images and must not trigger container-security");
            nonContainerResult["container_matrix"].Should().BeEmpty();
        }

        foreach (string dotnetContainerDependencyPath in new[]
        {
            "Directory.Packages.props",
            "docker/Dockerfile.dotnet",
            "packages/cli/src/Cadence.Cli.csproj",
            "packages/tooling_core/src/Services/Sample.cs",
        })
        {
            var dotnetContainerResult = RunClassifyScript(dotnetContainerDependencyPath);
            dotnetContainerResult["container_scan"].Should().Be("true", $"'{dotnetContainerDependencyPath}' must trigger container-security for active .NET images");
            ExtractMatrixTargets(dotnetContainerResult["container_matrix"]).Should().BeEquivalentTo("gateway", "platform-host", "beacon-portal", "kernel-api");
        }

        var scePython = RunClassifyScript("docker/sce/python/Dockerfile");
        scePython["container_scan"].Should().Be("true");
        ExtractMatrixTargets(scePython["container_matrix"]).Should().BeEquivalentTo("sce-python");

        var sceR = RunClassifyScript("docker/sce/r/Dockerfile");
        sceR["container_scan"].Should().Be("true");
        ExtractMatrixTargets(sceR["container_matrix"]).Should().BeEquivalentTo("sce-r");

        foreach (string allContainerDependencyPath in new[]
        {
            ".dockerignore",
            ".github/workflows/ci.yml",
        })
        {
            var allContainerResult = RunClassifyScript(allContainerDependencyPath);
            allContainerResult["container_scan"].Should().Be("true", $"'{allContainerDependencyPath}' must trigger container-security for all active images");
            ExtractMatrixTargets(allContainerResult["container_matrix"]).Should().BeEquivalentTo("gateway", "platform-host", "beacon-portal", "kernel-api", "sce-python", "sce-r");
        }
    }

    [Fact]
    public void ContainerScanTriggerGlobs_CoverEveryExplicitFileCopiedInDockerfileDotnet()
    {
        string dockerfilePath = Path.Combine(RepoRoot(), "docker", "Dockerfile.dotnet");
        string[] lines = File.ReadAllLines(dockerfilePath);

        var copiedFiles = new List<string>();
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (!line.StartsWith("COPY ", StringComparison.Ordinal))
            {
                continue;
            }

            var tokens = line["COPY ".Length..]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => !t.StartsWith("--", StringComparison.Ordinal))
                .ToList();
            if (tokens.Count < 2 || line.Contains("--from=", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (string source in tokens.Take(tokens.Count - 1))
            {
                if (source == "." || source.EndsWith('/'))
                {
                    continue;
                }

                copiedFiles.Add(source);
            }
        }

        copiedFiles.Should().NotBeEmpty();
        foreach (string source in copiedFiles)
        {
            CiPlan.IsContainerScanTrigger(source).Should().BeTrue(
                $"every explicit repository file copied in docker/Dockerfile.dotnet ('{source}') must be covered by CiPlan.ContainerScanTriggerGlobs");
        }
    }

    [Fact]
    public void ClassifyFrontendRouting_CoversEveryVitestRootSuiteAndImportedRelativeModule()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = RepoRoot();
        var testFiles = Directory.EnumerateFiles(Path.Combine(root, "scripts", "tests"), "*.test.mjs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", ".vitepress"), "*.test.mjs", SearchOption.AllDirectories)
                .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}.temp{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !p.Contains($"{Path.DirectorySeparatorChar}cache{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !p.Contains($"{Path.DirectorySeparatorChar}dist{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !p.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        testFiles.Should().NotBeEmpty();

        var checkedRelativePaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (string testFile in testFiles)
        {
            string testRelPath = Path.GetRelativePath(root, testFile).Replace('\\', '/');
            checkedRelativePaths.Add(testRelPath);

            string content = File.ReadAllText(testFile);
            string testDir = Path.GetDirectoryName(testFile)!;
            foreach (Match match in RelativeModuleImportOrRequire().Matches(content))
            {
                string specifier = match.Groups[1].Value;
                string resolvedFullPath = Path.GetFullPath(Path.Combine(testDir, specifier));
                File.Exists(resolvedFullPath).Should().BeTrue($"relative import '{specifier}' in '{testRelPath}' must resolve to a file");
                string resolvedRelPath = Path.GetRelativePath(root, resolvedFullPath).Replace('\\', '/');
                checkedRelativePaths.Add(resolvedRelPath);
            }
        }

        foreach (string relPath in checkedRelativePaths.OrderBy(p => p, StringComparer.Ordinal))
        {
            var result = RunClassifyScript(relPath);
            result["frontend"].Should().Be("true",
                $"vitest.config.mjs target '{relPath}' must set frontend=true in ci.yml classify so unit-tests executes and uploads vitest-docs.xml");
        }
    }

    private static Dictionary<string, string> RunClassifyScript(params string[] changedFiles)
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        int classifyIdx = Array.FindIndex(lines, l => l == "  classify:");
        int safeStart = Array.FindIndex(lines, classifyIdx, l => l.Trim() == "SAFE=true");
        int outputEnd = Array.FindIndex(lines, safeStart, l => l.Trim() == "} >> \"$GITHUB_OUTPUT\"");
        classifyIdx.Should().BeGreaterThan(0);
        safeStart.Should().BeGreaterThan(classifyIdx);
        outputEnd.Should().BeGreaterThan(safeStart);

        var scriptLines = lines[safeStart..(outputEnd + 1)]
            .Select(l => l.Length >= 10 ? l[10..] : string.Empty);
        string script = string.Join('\n', scriptLines);

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-classify-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllLines(Path.Combine(tempDir, "changed_files.txt"), changedFiles);
            string outputFile = Path.Combine(tempDir, "github_output.txt");
            File.WriteAllText(outputFile, string.Empty);

            var psi = new ProcessStartInfo("bash")
            {
                WorkingDirectory = tempDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.Environment["GITHUB_OUTPUT"] = outputFile;
            psi.ArgumentList.Add("-eo");
            psi.ArgumentList.Add("pipefail");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);

            using var proc = Process.Start(psi)!;
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            proc.ExitCode.Should().Be(0, $"classify script failed for [{string.Join(", ", changedFiles)}]: {stdout}\n{stderr}");

            var outputs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(outputFile))
            {
                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    outputs[line[..eq]] = line[(eq + 1)..];
                }
            }

            return outputs;
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static List<string> ExtractMatrixTargets(string matrixJson)
    {
        var node = JsonNode.Parse(matrixJson)!.AsObject();
        return [.. node["include"]!.AsArray().Select(item => item!["target"]!.GetValue<string>())];
    }

    [GeneratedRegex(@"(?:from\s+|require\s*\(\s*)[""'](\.\.?/[^""']+)[""']")]
    private static partial Regex RelativeModuleImportOrRequire();

}
