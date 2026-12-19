using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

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

        foreach (string gxpSnapshotPath in new[]
        {
            "docs/SDLC/Requirements_Traceability_Matrix.md",
            "docs/SDLC/IQ_OQ_PQ_Execution_Report.md",
            "docs/SDLC/runs/IQ_OQ_PQ_Execution_Report_20261219_042500.md",
        })
        {
            var gxpSnapshotResult = RunClassifyScript(gxpSnapshotPath);
            gxpSnapshotResult["dotnet"].Should().Be("true", $"'{gxpSnapshotPath}' is a GxP snapshot document and needs the .NET evidence suites");
            gxpSnapshotResult["frontend"].Should().Be("true", $"'{gxpSnapshotPath}' is a GxP snapshot document; without FRONTEND=true unit-tests is skipped and the snapshot comparison reports every Vitest-tagged test as not executed");
        }

        var beaconContracts = RunClassifyScript("products/beacon/Cadence.Beacon.Edge.Contracts/Dto.cs");
        beaconContracts["container_scan"].Should().Be("true");
        ExtractMatrixTargets(beaconContracts["container_matrix"]).Should().Contain("platform-host")
            .And.Contain("beacon-portal");

        var intelligenceSource = RunClassifyScript("apps/intelligence/src/Sample.cs");
        intelligenceSource["dotnet"].Should().Be("true");
        intelligenceSource["container_scan"].Should().Be("true");
        ExtractMatrixTargets(intelligenceSource["container_matrix"]).Should().Contain("kernel-api");

        var folioEcrfSource = RunClassifyScript("products/folio/Cadence.Products.Folio.Ecrf/Sample.cs");
        folioEcrfSource["dotnet"].Should().Be("true");
        folioEcrfSource["container_scan"].Should().Be("true");
        ExtractMatrixTargets(folioEcrfSource["container_matrix"]).Should().Contain("platform-host")
            .And.Contain("kernel-api");

        var demoSeedJson = RunClassifyScript("packages/demo-fixtures/demo-seed.json");
        demoSeedJson["dotnet"].Should().Be("true", "packages/demo-fixtures/demo-seed.json is embedded into Cadence.Kernel.Host and must trigger DOTNET=true");
        demoSeedJson["container_scan"].Should().Be("true");
        ExtractMatrixTargets(demoSeedJson["container_matrix"]).Should().BeEquivalentTo("kernel-api");

        var demoFixturesTypeScript = RunClassifyScript("packages/demo-fixtures/src/index.ts");
        demoFixturesTypeScript["dotnet"].Should().Be("false", "TypeScript-only edits under packages/demo-fixtures/src/* must keep DOTNET=false");
        demoFixturesTypeScript["container_scan"].Should().Be("false", "TypeScript-only edits under packages/demo-fixtures/src/* must keep CONTAINER_SCAN=false");
        demoFixturesTypeScript["container_matrix"].Should().BeEmpty();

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
            ".github/actions/docker-buildx-cached/action.yml",
        })
        {
            var allContainerResult = RunClassifyScript(allContainerDependencyPath);
            allContainerResult["container_scan"].Should().Be("true", $"'{allContainerDependencyPath}' must trigger container-security for all active images");
            ExtractMatrixTargets(allContainerResult["container_matrix"]).Should().BeEquivalentTo("gateway", "platform-host", "beacon-portal", "kernel-api", "sce-python", "sce-r");
        }
    }

    [Fact]
    public void ClassifyRouting_CoversEveryActiveDotnetContainerHostProjectReferenceAndEmbeddedResource()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = RepoRoot();
        string catalogPath = Path.Combine(root, "scripts", "release-container-targets.json");
        var catalog = JsonNode.Parse(File.ReadAllText(catalogPath))!.AsArray();
        var activeDotnetTargets = catalog
            .Select(item => item!.AsObject())
            .Where(obj => string.Equals(obj["dockerfile"]!.GetValue<string>(), "docker/Dockerfile.dotnet", StringComparison.Ordinal))
            .Select(obj => (Target: obj["target"]!.GetValue<string>(), AppName: obj["app_name"]!.GetValue<string>()))
            .OrderBy(t => t.Target, StringComparer.Ordinal)
            .ToList();

        activeDotnetTargets.Select(t => t.Target).Should().BeEquivalentTo(
            "beacon-portal",
            "gateway",
            "kernel-api",
            "platform-host");

        var classifyCache = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        Dictionary<string, string> ClassifyCached(string relPath)
        {
            if (!classifyCache.TryGetValue(relPath, out var cached))
            {
                cached = RunClassifyScript(relPath);
                classifyCache[relPath] = cached;
            }

            return cached;
        }

        foreach (var (target, appName) in activeDotnetTargets)
        {
            string hostCsprojFullPath = ResolveActiveDotnetHostCsprojPath(root, appName);
            var (projectDirs, embeddedResourceFiles) = CollectTransitiveProjectDependencies(root, hostCsprojFullPath);

            projectDirs.Should().NotBeEmpty($"active .NET container target '{target}' must resolve at least its own project directory");

            foreach (string projectDirRelPath in projectDirs)
            {
                string probePath = $"{projectDirRelPath}/Sample.cs";
                var result = ClassifyCached(probePath);
                result["dotnet"].Should().Be(
                    "true",
                    $"ProjectReference directory '{projectDirRelPath}' of container target '{target}' must set dotnet=true");
                result["container_scan"].Should().Be(
                    "true",
                    $"ProjectReference directory '{projectDirRelPath}' of container target '{target}' must set container_scan=true");
                ExtractMatrixTargets(result["container_matrix"]).Should().Contain(
                    target,
                    $"ProjectReference directory '{projectDirRelPath}' is compiled into container target '{target}' and must route to '{target}' in container_matrix");
                CiPlan.IsContainerScanTrigger(probePath).Should().BeTrue(
                    $"CiPlan.IsContainerScanTrigger must match '{probePath}' for container target '{target}'");
            }

            foreach (string embeddedRelPath in embeddedResourceFiles)
            {
                var result = ClassifyCached(embeddedRelPath);
                result["dotnet"].Should().Be(
                    "true",
                    $"EmbeddedResource '{embeddedRelPath}' of container target '{target}' must set dotnet=true");
                result["container_scan"].Should().Be(
                    "true",
                    $"EmbeddedResource '{embeddedRelPath}' of container target '{target}' must set container_scan=true");
                ExtractMatrixTargets(result["container_matrix"]).Should().Contain(
                    target,
                    $"EmbeddedResource '{embeddedRelPath}' is embedded into container target '{target}' and must route to '{target}' in container_matrix");
                CiPlan.IsContainerScanTrigger(embeddedRelPath).Should().BeTrue(
                    $"CiPlan.IsContainerScanTrigger must match EmbeddedResource '{embeddedRelPath}' for container target '{target}'");
            }
        }
    }

    private static string ResolveActiveDotnetHostCsprojPath(string repoRoot, string appName)
    {
        string relativeDir = appName switch
        {
            "platform-host" => Path.Combine("platform", "host", "Cadence.Platform.Host"),
            "beacon-portal" => Path.Combine("products", "beacon", "portal"),
            _ => Path.Combine("apps", appName, "src"),
        };

        string fullDir = Path.Combine(repoRoot, relativeDir);
        Directory.Exists(fullDir).Should().BeTrue($"container host directory '{relativeDir}' for '{appName}' must exist");
        string[] csprojs = Directory.GetFiles(fullDir, "*.csproj", SearchOption.TopDirectoryOnly);
        csprojs.Should().ContainSingle($"container host directory '{relativeDir}' for '{appName}' must contain a single .csproj");
        return Path.GetFullPath(csprojs[0]);
    }

    private static (List<string> ProjectDirs, List<string> EmbeddedResourceFiles) CollectTransitiveProjectDependencies(
        string repoRoot,
        string rootCsprojFullPath)
    {
        var visitedProjects = new HashSet<string>(StringComparer.Ordinal);
        var projectDirs = new SortedSet<string>(StringComparer.Ordinal);
        var embeddedFiles = new SortedSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(rootCsprojFullPath));

        while (pending.Count > 0)
        {
            string currentCsproj = pending.Pop();
            if (!visitedProjects.Add(currentCsproj))
            {
                continue;
            }

            File.Exists(currentCsproj).Should().BeTrue($"referenced project '{currentCsproj}' must exist on disk");
            string projectDir = Path.GetDirectoryName(currentCsproj)!;
            projectDirs.Add(Path.GetRelativePath(repoRoot, projectDir).Replace('\\', '/'));

            var doc = XDocument.Load(currentCsproj);
            foreach (var element in doc.Descendants())
            {
                string? include = element.Attribute("Include")?.Value;
                if (string.IsNullOrWhiteSpace(include))
                {
                    continue;
                }

                string normalizedInclude = include.Replace('\\', '/');
                if (string.Equals(element.Name.LocalName, "ProjectReference", StringComparison.Ordinal))
                {
                    string refFullPath = Path.GetFullPath(Path.Combine(projectDir, normalizedInclude));
                    pending.Push(refFullPath);
                }
                else if (string.Equals(element.Name.LocalName, "EmbeddedResource", StringComparison.Ordinal))
                {
                    var expanded = ExpandEmbeddedResourcePaths(projectDir, normalizedInclude);
                    expanded.Should().NotBeEmpty(
                        $"EmbeddedResource '{include}' in '{Path.GetRelativePath(repoRoot, currentCsproj).Replace('\\', '/')}' must match at least one real file on disk");
                    foreach (string fullPath in expanded)
                    {
                        embeddedFiles.Add(Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/'));
                    }
                }
            }
        }

        return ([.. projectDirs], [.. embeddedFiles]);
    }

    private static List<string> ExpandEmbeddedResourcePaths(string projectDir, string normalizedInclude)
    {
        if (!normalizedInclude.Contains('*', StringComparison.Ordinal) && !normalizedInclude.Contains('?', StringComparison.Ordinal))
        {
            string exactPath = Path.GetFullPath(Path.Combine(projectDir, normalizedInclude));
            return File.Exists(exactPath) ? [exactPath] : [];
        }

        string[] segments = normalizedInclude.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int wildcardIndex = Array.FindIndex(segments, s => s.Contains('*', StringComparison.Ordinal) || s.Contains('?', StringComparison.Ordinal));
        string staticPrefix = wildcardIndex > 0 ? string.Join('/', segments[..wildcardIndex]) : string.Empty;
        string searchRoot = Path.GetFullPath(string.IsNullOrEmpty(staticPrefix) ? projectDir : Path.Combine(projectDir, staticPrefix));
        if (!Directory.Exists(searchRoot))
        {
            return [];
        }

        string globSuffix = string.Join('/', segments[wildcardIndex..]);
        bool recursive = globSuffix.Contains("**", StringComparison.Ordinal);
        var regex = BuildGlobRegex(globSuffix);

        return Directory.EnumerateFiles(searchRoot, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .Where(file => regex.IsMatch(Path.GetRelativePath(searchRoot, file).Replace('\\', '/')))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();
    }

    private static Regex BuildGlobRegex(string glob)
    {
        string escaped = Regex.Escape(glob)
            .Replace(@"\*\*/", "(?:.*/)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal)
            .Replace(@"\?", "[^/]", StringComparison.Ordinal);
        return new Regex($"^{escaped}$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);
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
    public void ContainerScanTriggerGlobs_CoverEveryLocalCompositeActionUsedByContainerJobs()
    {
        string ciWorkflowPath = Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml");
        var jobs = CiWorkflowParser.ParseWorkflow(File.ReadAllLines(ciWorkflowPath));

        string[] containerJobKeys = ["container-security-preflight", "container-security"];
        var localCompositeActions = new SortedSet<string>(StringComparer.Ordinal);

        foreach (string jobKey in containerJobKeys)
        {
            var job = jobs.Should().ContainSingle(
                j => string.Equals(j.Key, jobKey, StringComparison.Ordinal),
                $"ci.yml must define container job '{jobKey}'").Subject;

            foreach (var step in job.Steps)
            {
                if (step.Uses is not null && step.Uses.StartsWith("./.github/actions/", StringComparison.Ordinal))
                {
                    localCompositeActions.Add(step.Uses.TrimEnd('/'));
                }
            }
        }

        localCompositeActions.Should().NotBeEmpty(
            "container-security-preflight and container-security must reference at least one local composite action");

        var expectedActiveTargets = CiPlan.ActiveContainerScanTargets
            .Select(t => t.Target)
            .ToArray();

        foreach (string actionUses in localCompositeActions)
        {
            string actionManifestPath = $"{actionUses[2..]}/action.yml";
            CiPlan.IsContainerScanTrigger(actionManifestPath).Should().BeTrue(
                $"local composite action '{actionUses}' used by container jobs must match CiPlan.IsContainerScanTrigger('{actionManifestPath}')");

            if (!OperatingSystem.IsWindows())
            {
                var result = RunClassifyScript(actionManifestPath);
                result["container_scan"].Should().Be(
                    "true",
                    $"local composite action '{actionUses}' used by container jobs must emit container_scan=true in ci.yml classify");
                ExtractMatrixTargets(result["container_matrix"]).Should().BeEquivalentTo(
                    expectedActiveTargets,
                    $"local composite action '{actionUses}' used by container jobs must trigger all active container targets");
            }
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

    private enum ScriptNonDomainDispositionKind
    {
        UnconditionalCiJob,
        LocalOnlyHelper,
    }

    private sealed record ScriptNonDomainDisposition(ScriptNonDomainDispositionKind Kind, string Rationale);

    private static readonly string[] ClassifyDomainOutputKeys =
    [
        "dotnet",
        "frontend",
        "docs",
        "ci_pipeline",
        "workflows",
        "container_scan",
    ];

    private static readonly IReadOnlyDictionary<string, ScriptNonDomainDisposition> NonDomainScriptDispositions =
        new Dictionary<string, ScriptNonDomainDisposition>(StringComparer.Ordinal)
        {
            ["scripts/test_installer_checksums.sh"] = new(
                ScriptNonDomainDispositionKind.UnconditionalCiJob,
                "Executed unconditionally in ci.yml static-and-lint on every pull_request and merge_group."),
            ["scripts/local_stack_nodocker.sh"] = new(
                ScriptNonDomainDispositionKind.LocalOnlyHelper,
                "Strictly local-only non-Docker developer stack helper; not invoked by CI workflows or automated tests."),
            ["scripts/verify-restore-rto.mjs"] = new(
                ScriptNonDomainDispositionKind.LocalOnlyHelper,
                "Strictly local-only manual restore RTO verification helper; not invoked by CI workflows or automated tests."),
        };

    [Fact]
    public void ClassifyScriptsRouting_CoversEveryTrackedScriptWithFailClosedDispositionGuard()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = RepoRoot();
        string scriptsDir = Path.Combine(root, "scripts");
        var scriptRelativePaths = Directory.EnumerateFiles(scriptsDir, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/'))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        scriptRelativePaths.Should().NotBeEmpty("scripts/ must contain tracked automation scripts");

        var violations = ValidateScriptsClassificationContract(root, scriptRelativePaths, NonDomainScriptDispositions);
        violations.Should().BeEmpty(
            "every file under scripts/ must route to at least one CI domain in .github/workflows/ci.yml (classify) or have a valid, non-workflow/non-test-referenced disposition");

        // Explicit assertions for release-critical catalog and release/governance/CLI scripts.
        CiPlan.ContainerScanTriggerGlobs.Should().Contain("scripts/release-container-targets.json");
        CiPlan.IsContainerScanTrigger("scripts/release-container-targets.json").Should().BeTrue();

        var releaseCatalog = RunClassifyScript("scripts/release-container-targets.json");
        releaseCatalog["dotnet"].Should().Be("true", "scripts/release-container-targets.json must trigger DOTNET=true");
        releaseCatalog["container_scan"].Should().Be("true", "scripts/release-container-targets.json must trigger CONTAINER_SCAN=true");
        ExtractMatrixTargets(releaseCatalog["container_matrix"]).Should().BeEquivalentTo(
            "beacon-portal",
            "gateway",
            "kernel-api",
            "platform-host",
            "sce-python",
            "sce-r");

        foreach (string dotnetScript in new[]
        {
            "scripts/verify-release-envelope.mjs",
            "scripts/run-annex11-recovery-rehearsal.sh",
            "scripts/run-postgres-test-shard.sh",
            "scripts/generate-adr-register.mjs",
            "scripts/setup_wizard.sh",
            "scripts/setup_wizard.ps1",
            "scripts/claude_session_start.sh",
            "scripts/migrate_service_wizard.sh",
            "scripts/migrate_service_wizard.ps1",
        })
        {
            var result = RunClassifyScript(dotnetScript);
            result["dotnet"].Should().Be("true", $"'{dotnetScript}' must trigger DOTNET=true in ci.yml classify");
            if (dotnetScript.EndsWith(".sh", StringComparison.Ordinal))
            {
                result["is_safe"].Should().Be("false", $"shell script '{dotnetScript}' must preserve SAFE=false");
            }
        }

        var setupGitHooks = RunClassifyScript("scripts/setup-git-hooks.js");
        setupGitHooks["frontend"].Should().Be("true", "scripts/setup-git-hooks.js is invoked by root package.json prepare and must trigger FRONTEND=true");
    }

    [Fact]
    public void ClassifyScriptsContractGuard_FailsDeterministicallyForUnclassifiedOrMisclassifiedScripts()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = RepoRoot();

        // 1. Synthetic unclassified script must fail closed with an actionable error naming the script.
        const string syntheticScript = "scripts/unclassified-synthetic-probe.sh";
        var unclassifiedViolations = ValidateScriptsClassificationContract(
            root,
            [syntheticScript],
            new Dictionary<string, ScriptNonDomainDisposition>(StringComparer.Ordinal));
        unclassifiedViolations.Should().ContainSingle(v =>
            v.Contains(syntheticScript, StringComparison.Ordinal)
            && v.Contains("matches no CI domain", StringComparison.Ordinal));

        // 2. Placing a workflow- or test-referenced script in the non-domain disposition list must fail closed.
        var misclassifiedDispositions = new Dictionary<string, ScriptNonDomainDisposition>(StringComparer.Ordinal)
        {
            ["scripts/verify-release-envelope.mjs"] = new(
                ScriptNonDomainDispositionKind.LocalOnlyHelper,
                "Invalid test probe: verify-release-envelope.mjs is referenced by release workflows and unit tests."),
            ["scripts/run-annex11-recovery-rehearsal.sh"] = new(
                ScriptNonDomainDispositionKind.LocalOnlyHelper,
                "Invalid test probe: run-annex11-recovery-rehearsal.sh is referenced by release and nightly workflows."),
        };

        var misclassifiedViolations = ValidateScriptsClassificationContract(
            root,
            ["scripts/verify-release-envelope.mjs", "scripts/run-annex11-recovery-rehearsal.sh"],
            misclassifiedDispositions);
        misclassifiedViolations.Should().Contain(v =>
            v.Contains("scripts/verify-release-envelope.mjs", StringComparison.Ordinal)
            && v.Contains("referenced by", StringComparison.Ordinal));
        misclassifiedViolations.Should().Contain(v =>
            v.Contains("scripts/run-annex11-recovery-rehearsal.sh", StringComparison.Ordinal)
            && v.Contains("referenced by", StringComparison.Ordinal));
    }

    private static List<string> ValidateScriptsClassificationContract(
        string repoRoot,
        IReadOnlyList<string> scriptRelativePaths,
        IReadOnlyDictionary<string, ScriptNonDomainDisposition> dispositions)
    {
        var violations = new List<string>();
        var scriptSet = new HashSet<string>(scriptRelativePaths, StringComparer.Ordinal);

        foreach (string dispositionPath in dispositions.Keys.OrderBy(p => p, StringComparer.Ordinal))
        {
            if (!scriptSet.Contains(dispositionPath))
            {
                violations.Add($"Stale non-domain disposition entry '{dispositionPath}' does not exist under scripts/.");
            }
        }

        var workflowFiles = Directory.EnumerateFiles(Path.Combine(repoRoot, ".github", "workflows"), "*.yml", SearchOption.TopDirectoryOnly)
            .Select(path => (RelativePath: Path.GetRelativePath(repoRoot, path).Replace('\\', '/'), Content: File.ReadAllText(path)))
            .OrderBy(item => item.RelativePath, StringComparer.Ordinal)
            .ToList();

        string selfTestPath = Path.Combine("tests", "Cadence.UnitTests", "Packages", "LocalCiPlanTests.Classify.cs").Replace('\\', '/');
        var testSourceFiles = Directory.EnumerateFiles(Path.Combine(repoRoot, "tests"), "*.cs", SearchOption.AllDirectories)
            .Select(path => (RelativePath: Path.GetRelativePath(repoRoot, path).Replace('\\', '/'), Content: File.ReadAllText(path)))
            .Where(item => !string.Equals(item.RelativePath, selfTestPath, StringComparison.Ordinal))
            .OrderBy(item => item.RelativePath, StringComparer.Ordinal)
            .ToList();

        foreach (string scriptPath in scriptRelativePaths)
        {
            var outputs = RunClassifyScript(scriptPath);
            var matchedDomains = ClassifyDomainOutputKeys
                .Where(key => string.Equals(outputs.GetValueOrDefault(key), "true", StringComparison.Ordinal))
                .ToList();

            bool hasDisposition = dispositions.TryGetValue(scriptPath, out var disposition);
            if (matchedDomains.Count == 0 && !hasDisposition)
            {
                violations.Add(
                    $"Unclassified script '{scriptPath}' matches no CI domain ({string.Join(", ", ClassifyDomainOutputKeys)}) in .github/workflows/ci.yml (classify). "
                    + "Route it to its owning CI domain in .github/workflows/ci.yml or document it in NonDomainScriptDispositions if it is strictly local-only or runs unconditionally.");
                continue;
            }

            if (hasDisposition && matchedDomains.Count > 0)
            {
                violations.Add(
                    $"Script '{scriptPath}' is listed in NonDomainScriptDispositions but already routes to CI domain(s) [{string.Join(", ", matchedDomains)}]; remove it from NonDomainScriptDispositions.");
            }

            if (hasDisposition && disposition is not null)
            {
                string fileName = Path.GetFileName(scriptPath);
                var referencingWorkflows = workflowFiles
                    .Where(wf => wf.Content.Contains(scriptPath, StringComparison.Ordinal) || wf.Content.Contains(fileName, StringComparison.Ordinal))
                    .Select(wf => wf.RelativePath)
                    .ToList();

                var nonCiWorkflows = referencingWorkflows
                    .Where(wf => !string.Equals(wf, ".github/workflows/ci.yml", StringComparison.Ordinal))
                    .ToList();

                if (nonCiWorkflows.Count > 0)
                {
                    violations.Add(
                        $"Disposition script '{scriptPath}' is referenced by release/sync/nightly workflow(s) [{string.Join(", ", nonCiWorkflows)}] and must be routed to a CI domain instead of NonDomainScriptDispositions.");
                }

                if (disposition.Kind == ScriptNonDomainDispositionKind.LocalOnlyHelper && referencingWorkflows.Count > 0)
                {
                    violations.Add(
                        $"Local-only disposition script '{scriptPath}' is referenced by workflow(s) [{string.Join(", ", referencingWorkflows)}] and must not be marked local-only.");
                }

                if (disposition.Kind == ScriptNonDomainDispositionKind.UnconditionalCiJob
                    && !referencingWorkflows.Contains(".github/workflows/ci.yml", StringComparer.Ordinal))
                {
                    violations.Add(
                        $"Unconditional-CI disposition script '{scriptPath}' is not referenced by .github/workflows/ci.yml.");
                }

                var referencingTests = testSourceFiles
                    .Where(t => t.Content.Contains(scriptPath, StringComparison.Ordinal) || t.Content.Contains(fileName, StringComparison.Ordinal))
                    .Select(t => t.RelativePath)
                    .ToList();

                if (referencingTests.Count > 0)
                {
                    violations.Add(
                        $"Disposition script '{scriptPath}' is referenced by .NET test file(s) [{string.Join(", ", referencingTests)}] and must be routed to DOTNET=true instead of NonDomainScriptDispositions.");
                }
            }
        }

        return violations;
    }

    [GeneratedRegex(@"(?:from\s+|require\s*\(\s*)[""'](\.\.?/[^""']+)[""']")]
    private static partial Regex RelativeModuleImportOrRequire();

}
