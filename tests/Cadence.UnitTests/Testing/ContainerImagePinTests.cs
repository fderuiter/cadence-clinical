using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.OpenApi;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Testing;

/// <summary>
/// Keeps container base image pins, non-root <c>USER</c> rules, <c>APP_NAME</c> targets, Hadolint discovery, CLI tool
/// manifests, MSBuild cohort properties and skew targets, <c>pnpm</c> workspace catalog references,
/// <see cref="DependencyValidatorService"/>, and Dependabot rules aligned with <c>global.json</c>,
/// <c>Directory.Build.props</c>, ADR-2233, ADR-2327, ADR-2527, and ADR-2528.
/// </summary>
public sealed partial class ContainerImagePinTests
{
    private static readonly string Root = OpenApiToolingService.FindRepoRoot();
    private static readonly string[] PackageDependencySections =
        ["dependencies", "devDependencies", "peerDependencies", "optionalDependencies"];

    [Fact]
    public void DotnetDockerfile_MatchesGlobalJsonAndDirectoryBuildPropsMajor()
    {
        using var globalJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "global.json")));
        string sdkVersion = globalJson.RootElement.GetProperty("sdk").GetProperty("version").GetString()!;
        string expectedMajor = sdkVersion.Split('.')[0];

        string buildProps = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));
        string tfmMajor = TargetFrameworkMajor().Match(buildProps).Groups[1].Value;
        tfmMajor.Should().Be(expectedMajor, "Directory.Build.props and global.json target the same .NET major (ADR-2233)");

        string dockerfile = File.ReadAllText(Path.Combine(Root, "docker", "Dockerfile.dotnet"));
        var dotnetStages = DotnetBaseImage().Matches(dockerfile);
        dotnetStages.Should().HaveCount(2, "Dockerfile.dotnet defines the SDK dev stage and the ASP.NET runtime stage");

        foreach (Match match in dotnetStages)
        {
            match.Groups["major"].Value.Should().Be(expectedMajor,
                $"mcr.microsoft.com/dotnet/{match.Groups["repo"].Value} must stay on .NET {expectedMajor}");
            match.Groups["digest"].Value.Should().HaveLength(64);
        }

        DotnetEfHardcodedVersion().IsMatch(dockerfile).Should().BeFalse(
            "docker/Dockerfile.dotnet must derive dotnet-ef from .config/dotnet-tools.json instead of hardcoding a literal version");

        using var toolsJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, ".config", "dotnet-tools.json")));
        string dotnetEfVersion = toolsJson.RootElement.GetProperty("tools").GetProperty("dotnet-ef").GetProperty("version").GetString()!;
        dotnetEfVersion.Split('.')[0].Should().Be(expectedMajor,
            $".config/dotnet-tools.json dotnet-ef version must stay on .NET {expectedMajor}");
    }

    [Fact]
    public void DotnetToolsAndDockerfile_AlignDotnetEfWithDotNetServicingVersion()
    {
        var propsDoc = XDocument.Load(Path.Combine(Root, "Directory.Build.props"));
        string servicingVersion = ReadMsBuildProperty(propsDoc, "DotNetServicingVersion");
        servicingVersion.Should().StartWith("11.0.");

        using var toolsJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, ".config", "dotnet-tools.json")));
        var dotnetEf = toolsJson.RootElement.GetProperty("tools").GetProperty("dotnet-ef");
        dotnetEf.GetProperty("version").GetString().Should().Be(servicingVersion,
            ".config/dotnet-tools.json must align dotnet-ef with $(DotNetServicingVersion)");
        dotnetEf.GetProperty("rollForward").GetBoolean().Should().BeFalse(
            "dotnet-ef must disable rollForward for deterministic CLI execution");

        string dockerfile = File.ReadAllText(Path.Combine(Root, "docker", "Dockerfile.dotnet"));
        DotnetEfHardcodedVersion().IsMatch(dockerfile).Should().BeFalse(
            "docker/Dockerfile.dotnet must not hardcode a dotnet-ef --version literal");
        dockerfile.Should().Contain("COPY .config/dotnet-tools.json",
            "docker/Dockerfile.dotnet must copy .config/dotnet-tools.json before installing dotnet-ef")
            .And.Contain("dotnet tool install --global dotnet-ef --version",
                "docker/Dockerfile.dotnet must install global dotnet-ef using the version derived from .config/dotnet-tools.json");
    }

    [Fact]
    public void SceDockerfiles_MatchOpenApiAndAdr2327RuntimeBaselines()
    {
        using var interopSpec = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(Root, "docs", "openapi", "interop_openapi.json")));
        var sceProperties = interopSpec.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("Interop_ExecutionSandboxConfigDto")
            .GetProperty("properties");

        string expectedPython = sceProperties.GetProperty("python_version").GetProperty("default").GetString()!;
        string expectedR = sceProperties.GetProperty("r_version").GetProperty("default").GetString()!;
        expectedPython.Should().Be("3.14.0", "ADR-2327 and interop_openapi.json lock the GxP Python statistical runtime baseline to 3.14.0");
        expectedR.Should().Be("4.4.2", "interop_openapi.json locks the GxP R statistical runtime baseline to 4.4.2");

        string expectedPythonMajorMinor = string.Join('.', expectedPython.Split('.')[..2]);
        string pythonDockerfile = File.ReadAllText(Path.Combine(Root, "docker", "sce", "python", "Dockerfile"));
        var pythonMatch = ScePythonBaseImage().Match(pythonDockerfile);
        pythonMatch.Success.Should().BeTrue("docker/sce/python/Dockerfile must pin python:<major.minor>-slim@sha256:<digest>");
        pythonMatch.Groups["version"].Value.Should().Be(expectedPythonMajorMinor);

        string rDockerfile = File.ReadAllText(Path.Combine(Root, "docker", "sce", "r", "Dockerfile"));
        var rMatch = SceRBaseImage().Match(rDockerfile);
        rMatch.Success.Should().BeTrue("docker/sce/r/Dockerfile must pin r-base:<version>@sha256:<digest>");
        rMatch.Groups["version"].Value.Should().Be(expectedR);
    }

    [Fact]
    public void EveryDockerfileAndComposeImage_IsPinnedBySha256Digest()
    {
        var dockerfiles = LocalCiEnvironment.DiscoverFiles(
            Root,
            new CiStep("static-and-lint", "Run Hadolint on Dockerfiles") { Files = CiFileSource.Dockerfiles },
            "origin/main");

        dockerfiles.Should().Equal(
            "./docker/Dockerfile.dotnet",
            "./docker/sce/python/Dockerfile",
            "./docker/sce/r/Dockerfile");

        foreach (string relativePath in dockerfiles)
        {
            string fullPath = Path.Combine(Root, relativePath.TrimStart('.', '/'));
            var stages = new HashSet<string>(StringComparer.Ordinal);

            foreach (string rawLine in File.ReadAllLines(fullPath))
            {
                var fromMatch = FromInstruction().Match(rawLine);
                if (!fromMatch.Success)
                {
                    continue;
                }

                string imageRef = fromMatch.Groups["image"].Value;
                if (!stages.Contains(imageRef))
                {
                    Sha256PinnedImage().IsMatch(imageRef).Should().BeTrue(
                        $"external base image '{imageRef}' in {relativePath} must pin both a tag and @sha256 digest");
                }

                if (fromMatch.Groups["alias"].Success)
                {
                    stages.Add(fromMatch.Groups["alias"].Value);
                }
            }
        }

        string compose = File.ReadAllText(Path.Combine(Root, "docker", "docker-compose.yml"));
        var composeImages = ComposeImageLine().Matches(compose).Select(m => m.Groups["image"].Value).ToList();
        composeImages.Should().NotBeEmpty();
        composeImages.Should().AllSatisfy(image =>
            Sha256PinnedImage().IsMatch(image).Should().BeTrue(
                $"compose image '{image}' must pin both a tag and @sha256 digest"));
    }

    [Fact]
    public void EveryRuntimeAndSceDockerfile_RunsAsNonRootUser()
    {
        foreach (string relativePath in new[]
        {
            "docker/Dockerfile.dotnet",
            "docker/sce/python/Dockerfile",
            "docker/sce/r/Dockerfile",
        })
        {
            string content = File.ReadAllText(Path.Combine(Root, relativePath));
            string finalStage = content[(content.LastIndexOf("\nFROM ", StringComparison.Ordinal) + 1)..];
            var users = UserInstruction().Matches(finalStage).Select(m => m.Groups["user"].Value).ToList();

            users.Should().NotBeEmpty($"{relativePath} final stage must declare a non-root USER");
            string activeUser = users[^1].Split(':')[0];
            activeUser.Should().NotBe("root").And.NotBe("0");

            if (relativePath.StartsWith("docker/sce/", StringComparison.Ordinal))
            {
                finalStage.Should().Contain($"chown -R {activeUser}:{activeUser} /workspace",
                    $"{relativePath} must grant /workspace ownership to '{activeUser}'");
            }
            else if (string.Equals(relativePath, "docker/Dockerfile.dotnet", StringComparison.Ordinal))
            {
                activeUser.Should().Be("app");
                int dirProvisionIndex = finalStage.IndexOf("install -d -m 0700 -o app -g app /var/lib/cadence/dpkeys", StringComparison.Ordinal);
                int userAppIndex = finalStage.LastIndexOf("USER app", StringComparison.Ordinal);
                dirProvisionIndex.Should().BeGreaterThanOrEqualTo(0,
                    "docker/Dockerfile.dotnet runtime stage must provision /var/lib/cadence/dpkeys owned by app:app with mode 0700");
                dirProvisionIndex.Should().BeLessThan(userAppIndex,
                    "docker/Dockerfile.dotnet must provision /var/lib/cadence/dpkeys before switching to USER app");
                finalStage.Should().Contain("CADENCE_DATA_PROTECTION_KEYS_PATH=/var/lib/cadence/dpkeys"); // pragma: allowlist secret
            }
        }
    }

    [Fact]
    public void DotnetComposeStack_PersistsEncryptedDataProtectionKeysOnSharedVolume()
    {
        string compose = File.ReadAllText(Path.Combine(Root, "docker", "docker-compose.yml"));

        compose.Should().Contain("dataprotection_keys:/var/lib/cadence/dpkeys")
            .And.Contain("CADENCE_DATA_PROTECTION_KEY:")
            .And.Contain("CADENCE_DATA_PROTECTION_KEYS_PATH: /var/lib/cadence/dpkeys")
            .And.Contain("\n  dataprotection_keys:");

        int etmfStart = compose.IndexOf("\n  etmf:\n", StringComparison.Ordinal);
        int interopStart = compose.IndexOf("\n  interop:\n", StringComparison.Ordinal);
        etmfStart.Should().BeGreaterThan(0);
        interopStart.Should().BeGreaterThan(etmfStart);
        string etmfBlock = compose[etmfStart..interopStart];
        etmfBlock.Should().Contain("dataprotection_keys:/var/lib/cadence/dpkeys",
            "etmf overrides volumes for etmf_storage and must retain the dataprotection_keys volume mount");

        int gatewayStart = compose.IndexOf("\n  gateway:\n", StringComparison.Ordinal);
        int designerStart = compose.IndexOf("\n  designer:\n", StringComparison.Ordinal);
        int platformHostStart = compose.IndexOf("\n  platform-host:\n", StringComparison.Ordinal);
        compose[gatewayStart..designerStart].Should().Contain("<<: *dotnet-service")
            .And.Contain("<<: *dotnet-env")
            .And.NotContain("*db-env")
            .And.NotContain("*db-depends");
        compose[designerStart..platformHostStart].Should().Contain("<<: *dotnet-service")
            .And.Contain("<<: *dotnet-env")
            .And.NotContain("*db-env")
            .And.NotContain("*db-depends");
    }

    [Fact]
    public void ComposeAndCiAppNameTargets_ResolveToExistingServiceProjects()
    {
        string compose = File.ReadAllText(Path.Combine(Root, "docker", "docker-compose.yml"));
        ComposeDotnetBuilds().Matches(compose).Should().HaveCount(17,
            "docker-compose.yml builds all 16 .NET services plus dotnet-dev from docker/Dockerfile.dotnet");

        var composeApps = ComposeAppName().Matches(compose).Select(m => m.Groups["app"].Value).ToList();
        composeApps.Should().HaveCount(16).And.OnlyHaveUniqueItems();

        string ci = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "ci.yml"));
        string nightly = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "nightly-assurance.yml"));
        string buildxAction = File.ReadAllText(Path.Combine(Root, ".github", "actions", "docker-buildx-cached", "action.yml"));
        var nightlyTargets = CiMatrixTarget().Matches(nightly).Select(m => m.Groups["target"].Value).ToList();
        List<string> expectedTargets = [.. composeApps, "sce-python", "sce-r"];
        nightlyTargets.Should().Equal(expectedTargets);

        buildxAction.Should().Contain("docker/setup-buildx-action@")
            .And.Contain("mirror.gcr.io/moby/buildkit:buildx-stable-1@sha256:")
            .And.Contain("docker/build-push-action@")
            .And.Contain("file: docker/Dockerfile.dotnet")
            .And.Contain("target: restore")
            .And.Contain("cache-from: type=gha,scope=dotnet-restore")
            .And.Contain("cache-to: type=gha,scope=dotnet-restore,mode=max")
            .And.Contain("inputs.file == 'docker/Dockerfile.dotnet' && 'type=gha,scope=dotnet-restore' || ''")
            .And.Contain("type=gha,scope=img-${{ inputs.target-name }}")
            .And.Contain("cache-to: type=gha,scope=img-${{ inputs.target-name }},mode=min")
            .And.Contain("Unsupported docker-buildx-cached mode")
            .And.Contain("value: ${{ steps.build_image.outputs.digest }}");

        int ciPreflightStart = ci.IndexOf("  container-security-preflight:", StringComparison.Ordinal);
        int ciContainerStart = ci.IndexOf("  container-security:", StringComparison.Ordinal);
        int ciUnitStart = ci.IndexOf("  unit-tests:", StringComparison.Ordinal);
        ciPreflightStart.Should().BeGreaterThan(0);
        ciContainerStart.Should().BeGreaterThan(ciPreflightStart);
        ciUnitStart.Should().BeGreaterThan(ciContainerStart);

        string ciPreflightSection = ci[ciPreflightStart..ciContainerStart];
        string ciContainerSection = ci[ciContainerStart..ciUnitStart];

        ciPreflightSection.Should().Contain("uses: ./.github/actions/docker-buildx-cached")
            .And.Contain("mode: preflight-restore")
            .And.Contain("contains(needs.classify.outputs.container_matrix, 'docker/Dockerfile.dotnet')")
            .And.Contain("persist-credentials: false")
            .And.NotContain("security-events: write")
            .And.NotContain("packages: write");

        ciContainerSection.Should().Contain("needs: [classify, container-security-preflight]")
            .And.Contain("needs.container-security-preflight.result == 'success' || needs.container-security-preflight.result == 'skipped'")
            .And.Contain("uses: ./.github/actions/docker-buildx-cached")
            .And.Contain("mode: build")
            .And.Contain("target-name: ${{ matrix.target }}")
            .And.Contain("load: \"true\"")
            .And.Contain("push: \"false\"")
            .And.NotContain("mode=max")
            .And.NotContain("docker/setup-buildx-action@")
            .And.NotContain("docker/build-push-action@")
            .And.Contain("output: \"trivy-results-${{ matrix.target }}.sarif\"")
            .And.Contain("limit-severities-for-sarif: true")
            .And.Contain("category: \"trivy-${{ matrix.target }}\"");

        ci.Should().Contain("docker compose -f docker/docker-compose.yml config -q");

        int preflightStart = nightly.IndexOf("  container-scan-preflight:", StringComparison.Ordinal);
        int legacyStart = nightly.IndexOf("  legacy-container-scan:", StringComparison.Ordinal);
        int annexStart = nightly.IndexOf("  annex11-rehearsal:", StringComparison.Ordinal);
        preflightStart.Should().BeGreaterThan(0);
        legacyStart.Should().BeGreaterThan(preflightStart);
        annexStart.Should().BeGreaterThan(legacyStart);

        string preflightSection = nightly[preflightStart..legacyStart];
        string legacySection = nightly[legacyStart..annexStart];

        preflightSection.Should().Contain("docker compose -f docker/docker-compose.yml config -q")
            .And.Contain("uses: ./.github/actions/docker-buildx-cached")
            .And.Contain("mode: preflight-restore")
            .And.NotContain("docker/setup-buildx-action@")
            .And.NotContain("docker/build-push-action@");
        legacySection.Should().Contain("needs: [container-scan-preflight]")
            .And.NotContain("docker compose -f docker/docker-compose.yml config -q")
            .And.Contain("uses: ./.github/actions/docker-buildx-cached")
            .And.Contain("mode: build")
            .And.Contain("target-name: ${{ matrix.target }}")
            .And.Contain("load: \"true\"")
            .And.Contain("push: \"false\"")
            .And.NotContain("docker/setup-buildx-action@")
            .And.NotContain("docker/build-push-action@")
            .And.NotContain("mode=max")
            .And.Contain("output: \"trivy-results-${{ matrix.target }}.sarif\"")
            .And.Contain("limit-severities-for-sarif: true")
            .And.Contain("category: \"trivy-${{ matrix.target }}\"");

        var nightlyDotnetApps = CiMatrixAppName().Matches(nightly).Select(m => m.Groups["app"].Value).ToList();
        nightlyDotnetApps.Should().Equal(composeApps);

        foreach (string appName in composeApps.Concat(nightlyDotnetApps).Distinct(StringComparer.Ordinal))
        {
            string projectDir = appName switch
            {
                "platform-host" => Path.Combine(Root, "platform", "host", "Cadence.Platform.Host"),
                "beacon-portal" => Path.Combine(Root, "products", "beacon", "portal"),
                _ => Path.Combine(Root, "apps", appName, "src"),
            };
            Directory.Exists(projectDir).Should().BeTrue($"APP_NAME '{appName}' must resolve to its .csproj project directory");
            Directory.GetFiles(projectDir, "*.csproj").Should().ContainSingle(
                $"project directory '{projectDir}' must contain a single .csproj for docker/Dockerfile.dotnet");
        }
    }

    [Fact]
    public void MsBuildPropsAndPackages_EliminateDuplicateCohortLiteralsAndAlignAppHost()
    {
        var propsDoc = XDocument.Load(Path.Combine(Root, "Directory.Build.props"));
        string[] cohortProperties =
        [
            "DotNetServicingVersion",
            "AspireHostingVersion",
            "IdentityModelVersion",
            "DotNetAiVersion",
            "OpenTelemetryVersion",
            "OpenTelemetryInstrumentationVersion",
            "MassTransitVersion",
            "FluentValidationVersion",
            "NpgsqlVersion",
        ];

        var cohortValues = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string propertyName in cohortProperties)
        {
            string value = ReadMsBuildProperty(propsDoc, propertyName).Trim();
            value.Should().NotBeNullOrWhiteSpace($"{propertyName} must be defined in Directory.Build.props");
            value.Should().NotContain("$(", $"{propertyName} must declare a concrete semver value");
            SemverVersion().IsMatch(value).Should().BeTrue($"{propertyName} ('{value}') must be a valid semantic version");
            cohortValues[propertyName] = value;
        }

        cohortValues["DotNetServicingVersion"].Should().StartWith("11.0.",
            "DotNetServicingVersion must remain on the .NET 11.0.x servicing line");
        int.Parse(cohortValues["DotNetAiVersion"].Split('.')[0], System.Globalization.CultureInfo.InvariantCulture)
            .Should().BeLessThan(12, "DotNetAiVersion must stay below 12.0 while targeting net11.0");
        cohortValues["MassTransitVersion"].Should().StartWith("8.",
            "MassTransitVersion must stay on Apache-2.0 8.x (ADR-2524)");

        var appHostDoc = XDocument.Load(Path.Combine(Root, "apps", "apphost", "src", "Cadence.AppHost.csproj"));
        string? appHostSdkVersion = appHostDoc.Descendants("Sdk")
            .FirstOrDefault(e => e.Attribute("Name")?.Value == "Aspire.AppHost.Sdk")
            ?.Attribute("Version")?.Value;
        appHostSdkVersion.Should().Be("$(AspireHostingVersion)",
            "Cadence.AppHost.csproj must inherit Aspire.AppHost.Sdk version from $(AspireHostingVersion)");

        var packagesDoc = XDocument.Load(Path.Combine(Root, "Directory.Packages.props"));
        var packageVersions = packagesDoc.Descendants("PackageVersion")
            .Select(e => (
                Id: e.Attribute("Include")?.Value ?? string.Empty,
                Version: e.Attribute("Version")?.Value ?? string.Empty))
            .ToList();

        packageVersions.Should().NotBeEmpty();

        foreach (var (id, version) in packageVersions)
        {
            if (id.StartsWith("Microsoft.Extensions.AI", StringComparison.Ordinal))
            {
                version.Should().Be("$(DotNetAiVersion)", $"{id} must reference $(DotNetAiVersion)");
            }
            else if (id.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal) ||
                     id.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                     id.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) ||
                     string.Equals(id, "System.Security.Cryptography.Pkcs", StringComparison.Ordinal))
            {
                version.Should().Be("$(DotNetServicingVersion)", $"{id} must reference $(DotNetServicingVersion)");
            }
            else if (id.StartsWith("Aspire.Hosting.", StringComparison.Ordinal))
            {
                version.Should().Be("$(AspireHostingVersion)", $"{id} must reference $(AspireHostingVersion)");
            }
            else if (id.StartsWith("Microsoft.IdentityModel.", StringComparison.Ordinal) ||
                     id.StartsWith("System.IdentityModel.", StringComparison.Ordinal))
            {
                version.Should().Be("$(IdentityModelVersion)", $"{id} must reference $(IdentityModelVersion)");
            }
            else if (id.StartsWith("OpenTelemetry", StringComparison.Ordinal))
            {
                version.Should().BeOneOf("$(OpenTelemetryVersion)", "$(OpenTelemetryInstrumentationVersion)");
            }
            else if (string.Equals(id, "MassTransit", StringComparison.Ordinal) ||
                     id.StartsWith("MassTransit.", StringComparison.Ordinal))
            {
                version.Should().Be("$(MassTransitVersion)", $"{id} must reference $(MassTransitVersion)");
            }
            else if (string.Equals(id, "FluentValidation", StringComparison.Ordinal) ||
                     id.StartsWith("FluentValidation.", StringComparison.Ordinal))
            {
                version.Should().Be("$(FluentValidationVersion)", $"{id} must reference $(FluentValidationVersion)");
            }
            else if (string.Equals(id, "Npgsql", StringComparison.Ordinal) ||
                     id.StartsWith("Npgsql.", StringComparison.Ordinal))
            {
                version.Should().Be("$(NpgsqlVersion)", $"{id} must reference $(NpgsqlVersion)");
            }
        }

        packageVersions
            .Where(p => !p.Version.StartsWith("$(", StringComparison.Ordinal) &&
                        !p.Id.StartsWith("Anthropic", StringComparison.Ordinal))
            .Select(p => (Family: p.Id.LastIndexOf('.') is > 0 and var lastDot ? p.Id[..lastDot] : p.Id, p.Version))
            .Should().OnlyHaveUniqueItems(
                "shared NuGet cohorts must use MSBuild properties in Directory.Build.props instead of repeating literal versions");

        string archUnitVersion = packageVersions
            .Single(p => string.Equals(p.Id, "TngTech.ArchUnitNET.xUnitV3", StringComparison.Ordinal))
            .Version;
        SemverVersion().IsMatch(archUnitVersion).Should().BeTrue(
            "Cadence.ArchitectureTests must bind ArchUnitNET through a valid semver TngTech.ArchUnitNET.xUnitV3 pin");

        string xunitV3Version = packageVersions
            .Single(p => string.Equals(p.Id, "xunit.v3", StringComparison.Ordinal))
            .Version;
        SemverVersion().IsMatch(xunitV3Version).Should().BeTrue(
            "xunit.v3 must declare a valid semver version in Directory.Packages.props");

        packageVersions.Select(p => p.Id).Should().NotContain(
            ["TngTech.ArchUnitNET.xUnit", "xunit", "xunit.assert", "xunit.core"],
            "legacy xunit v2 packages must never coexist with xunit.v3");

        string archAssetsPath = Path.Combine(Root, "tests", "Cadence.ArchitectureTests", "obj", "project.assets.json");
        File.Exists(archAssetsPath).Should().BeTrue("Cadence.ArchitectureTests must be restored before running tests");
        string archAssets = File.ReadAllText(archAssetsPath);
        archAssets.Should().Contain($"\"TngTech.ArchUnitNET.xUnitV3/{archUnitVersion}\"")
            .And.Contain($"\"TngTech.ArchUnitNET/{archUnitVersion}\"")
            .And.Contain($"\"xunit.v3.assert/{xunitV3Version}\"")
            .And.NotContain("\"TngTech.ArchUnitNET.xUnit/")
            .And.NotContain("\"xunit.assert/");

        foreach (string assetsFile in Directory.EnumerateFiles(Path.Combine(Root, "tests"), "project.assets.json", SearchOption.AllDirectories))
        {
            string assetsContent = File.ReadAllText(assetsFile);
            assetsContent.Should().NotContain("\"xunit.assert/",
                $"{Path.GetRelativePath(Root, assetsFile)} must not resolve xunit.assert 2.x");
            assetsContent.Should().NotContain("\"TngTech.ArchUnitNET.xUnit/",
                $"{Path.GetRelativePath(Root, assetsFile)} must not resolve legacy TngTech.ArchUnitNET.xUnit");
        }
    }

    [Fact]
    public void DirectoryBuildTargets_FailsCompilationOnDotNet12OrSplitIdentityModelOrAspireSkew()
    {
        var (dotNet12Exit, dotNet12Out) = RunSkewProbeBuild(
            """<ResolvedCompileFileDefinitions Include="Microsoft.Extensions.Logging.Abstractions.dll" NuGetPackageId="Microsoft.Extensions.Logging.Abstractions" NuGetPackageVersion="12.0.0" />""");
        dotNet12Exit.Should().NotBe(0, "resolving a .NET 12.0.0 framework package on net11.0 must fail compilation");
        dotNet12Out.Should().Contain("CADDEP001");

        var (identityExit, identityOut) = RunSkewProbeBuild(
            """
            <ResolvedCompileFileDefinitions Include="Microsoft.IdentityModel.Tokens.dll" NuGetPackageId="Microsoft.IdentityModel.Tokens" NuGetPackageVersion="8.23.0" />
            <ResolvedCompileFileDefinitions Include="Microsoft.IdentityModel.Protocols.dll" NuGetPackageId="Microsoft.IdentityModel.Protocols" NuGetPackageVersion="8.19.2" />
            """);
        identityExit.Should().NotBe(0, "splitting IdentityModel package versions must fail compilation");
        identityOut.Should().Contain("CADDEP002");

        var (aspireExit, aspireOut) = RunSkewProbeBuild(
            """<_PackageDependenciesDesignTime Include="Aspire.Hosting.AppHost/13.5.4" Name="Aspire.Hosting.AppHost" />""");
        aspireExit.Should().NotBe(0, "resolving an Aspire package version mismatched with $(AspireHostingVersion) must fail compilation");
        aspireOut.Should().Contain("CADDEP003");

        var (legacyXunitAssertExit, legacyXunitAssertOut) = RunSkewProbeBuild(
            """<ResolvedCompileFileDefinitions Include="xunit.assert.dll" NuGetPackageId="xunit.assert" NuGetPackageVersion="2.4.1" />""");
        legacyXunitAssertExit.Should().NotBe(0, "resolving xunit.assert 2.x on net11.0 must fail compilation");
        legacyXunitAssertOut.Should().Contain("CADDEP004");

        var (legacyArchUnitExit, legacyArchUnitOut) = RunSkewProbeBuild(
            """<ResolvedCompileFileDefinitions Include="ArchUnitNET.xUnit.dll" NuGetPackageId="TngTech.ArchUnitNET.xUnit" NuGetPackageVersion="0.13.5" />""");
        legacyArchUnitExit.Should().NotBe(0, "resolving legacy TngTech.ArchUnitNET.xUnit must fail compilation");
        legacyArchUnitOut.Should().Contain("CADDEP004");

        var (legacyXunitCoreExit, legacyXunitCoreOut) = RunSkewProbeBuild(
            """<_PackageDependenciesDesignTime Include="xunit.core/2.9.3" Name="xunit.core" />""");
        legacyXunitCoreExit.Should().NotBe(0, "resolving legacy xunit.core 2.x must fail compilation");
        legacyXunitCoreOut.Should().Contain("CADDEP004");

        var (splitXunitV3Exit, splitXunitV3Out) = RunSkewProbeBuild(
            """
            <ResolvedCompileFileDefinitions Include="xunit.v3.core.dll" NuGetPackageId="xunit.v3.core" NuGetPackageVersion="4.0.3" />
            <ResolvedCompileFileDefinitions Include="xunit.v3.assert.dll" NuGetPackageId="xunit.v3.assert" NuGetPackageVersion="4.0.0" />
            """);
        splitXunitV3Exit.Should().NotBe(0, "splitting xunit.v3 package versions must fail compilation");
        splitXunitV3Out.Should().Contain("CADDEP004");

        var (splitArchUnitExit, splitArchUnitOut) = RunSkewProbeBuild(
            """
            <ResolvedCompileFileDefinitions Include="ArchUnitNET.dll" NuGetPackageId="TngTech.ArchUnitNET" NuGetPackageVersion="0.13.5" />
            <ResolvedCompileFileDefinitions Include="ArchUnitNET.xUnitV3.dll" NuGetPackageId="TngTech.ArchUnitNET.xUnitV3" NuGetPackageVersion="0.13.4" />
            """);
        splitArchUnitExit.Should().NotBe(0, "splitting TngTech.ArchUnitNET package versions must fail compilation");
        splitArchUnitOut.Should().Contain("CADDEP004");

        var (alignedXunitV3Exit, alignedXunitV3Out) = RunSkewProbeBuild(
            """
            <ResolvedCompileFileDefinitions Include="xunit.v3.core.dll" NuGetPackageId="xunit.v3.core" NuGetPackageVersion="4.0.3" />
            <ResolvedCompileFileDefinitions Include="xunit.v3.assert.dll" NuGetPackageId="xunit.v3.assert" NuGetPackageVersion="4.0.3" />
            <_PackageDependenciesDesignTime Include="xunit.analyzers/2.3.0" Name="xunit.analyzers" />
            <_PackageDependenciesDesignTime Include="xunit.runner.visualstudio/4.0.1" Name="xunit.runner.visualstudio" />
            <ResolvedCompileFileDefinitions Include="ArchUnitNET.dll" NuGetPackageId="TngTech.ArchUnitNET" NuGetPackageVersion="0.13.5" />
            <ResolvedCompileFileDefinitions Include="ArchUnitNET.xUnitV3.dll" NuGetPackageId="TngTech.ArchUnitNET.xUnitV3" NuGetPackageVersion="0.13.5" />
            """);
        alignedXunitV3Exit.Should().Be(0, $"aligned xunit.v3 and TngTech.ArchUnitNET.xUnitV3 packages must pass: {alignedXunitV3Out}");
    }

    [Fact]
    public void PnpmWorkspaceCatalog_GovernsAllSharedFrontendPackagesWithoutDuplicateLiterals()
    {
        var catalog = ReadPnpmCatalog(Path.Combine(Root, "pnpm-workspace.yaml"));
        catalog.Should().ContainKeys(
            "@axe-core/playwright",
            "@playwright/test",
            "@types/node",
            "@typescript-eslint/eslint-plugin",
            "@typescript-eslint/parser",
            "@vitejs/plugin-vue",
            "@vitest/coverage-v8",
            "axe-core",
            "eslint-plugin-vue",
            "globals",
            "pinia",
            "typescript",
            "typescript-eslint",
            "vite",
            "vitest",
            "vue",
            "vue-router",
            "vue-tsc");

        // Compare the cohort with itself, not with a literal, so a Dependabot bump does not need a test edit.
        string typescriptEslintRange = catalog["typescript-eslint"];
        catalog["@typescript-eslint/eslint-plugin"].Should().Be(typescriptEslintRange);
        catalog["@typescript-eslint/parser"].Should().Be(typescriptEslintRange);

        var manifestPaths = DiscoverWorkspacePackageJsonPaths();
        manifestPaths.Should().HaveCountGreaterThanOrEqualTo(5);

        var literalByPackage = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (string manifestPath in manifestPaths)
        {
            string relative = Path.GetRelativePath(Root, manifestPath).Replace('\\', '/');
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));

            foreach (string section in PackageDependencySections)
            {
                if (!doc.RootElement.TryGetProperty(section, out var deps))
                {
                    continue;
                }

                foreach (var dep in deps.EnumerateObject())
                {
                    string spec = dep.Value.GetString()!;
                    if (catalog.ContainsKey(dep.Name))
                    {
                        spec.Should().Be("catalog:",
                            $"{relative} ({section}) must reference '{dep.Name}' via 'catalog:' instead of repeating a literal version");
                        continue;
                    }

                    if (spec.StartsWith("workspace:", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!literalByPackage.TryGetValue(dep.Name, out var owners))
                    {
                        owners = [];
                        literalByPackage[dep.Name] = owners;
                    }

                    owners.Add(relative);
                }
            }
        }

        literalByPackage.Where(kvp => kvp.Value.Count > 1).Should().BeEmpty(
            "every npm package referenced by more than one workspace package.json must live in pnpm-workspace.yaml catalog:");

        string lockfile = File.ReadAllText(Path.Combine(Root, "pnpm-lock.yaml"));
        lockfile.Should().Contain("catalogs:")
            .And.Contain("'@typescript-eslint/eslint-plugin':")
            .And.Contain($"specifier: {typescriptEslintRange}");
    }

    [Fact]
    public void Dependabot_CoversAllDockerDirectoriesAndEnforcesGroupsAndRuntimeIgnores()
    {
        string dependabot = File.ReadAllText(Path.Combine(Root, ".github", "dependabot.yml"));

        dependabot.Should().Contain("package-ecosystem: \"nuget\"")
            .And.Contain("dotnet-11-servicing:")
            .And.Contain("- \"dotnet-ef\"")
            .And.Contain("dotnet-ai:")
            .And.Contain("- \"Aspire.*\"")
            .And.Contain("- \"Npgsql*\"")
            .And.Contain("- \"Microsoft.IdentityModel.*\"")
            .And.Contain("- \"Anthropic*\"")
            .And.Contain("dotnet-testing:")
            .And.Contain("nuget-other:")
            .And.Contain("package-ecosystem: \"npm\"")
            .And.Contain("typescript-eslint:")
            .And.Contain("vitest:")
            .And.Contain("playwright:")
            .And.Contain("vue-vite:")
            .And.Contain("npm-other:")
            .And.Contain("package-ecosystem: \"docker\"")
            .And.Contain("dotnet-containers:")
            .And.Contain("directory: \"/docker\"")
            .And.Contain("directory: \"/docker/sce/python\"")
            .And.Contain("directory: \"/docker/sce/r\"")
            .And.Contain("package-ecosystem: \"docker-compose\"")
            .And.Contain("compose-images:")
            .And.Contain("package-ecosystem: \"github-actions\"")
            .And.Contain("github-actions:");

        DotnetServicingDotnetEfGroupRule().IsMatch(dependabot).Should().BeTrue(
            "dotnet-11-servicing must group dotnet-ef with $(DotNetServicingVersion)");
        OpenPullRequestsLimitLine().Matches(dependabot)
            .Select(m => int.Parse(m.Groups["limit"].Value, System.Globalization.CultureInfo.InvariantCulture))
            .Should().Equal([10, 10, 2, 2, 2, 2, 5],
                "dependabot.yml open-pull-requests-limit values must sum to 33 across nuget, npm, container, and github-actions blocks");

        ScheduleDayLine().Matches(dependabot)
            .Select(m => m.Groups["day"].Value)
            .Should().Equal(["monday", "tuesday", "wednesday", "thursday", "thursday", "wednesday", "friday"],
                "dependabot.yml weekly schedules must be staggered across Monday-Friday so ecosystems do not collide");
        ScheduleTimeUtcBlock().Matches(dependabot)
            .Should().HaveCount(7,
                "all 7 dependabot.yml update blocks must declare an explicit 06:00 UTC schedule");
        CooldownDefaultDaysBlock().Matches(dependabot)
            .Should().HaveCount(7,
                "all 7 dependabot.yml update blocks must enforce a 7-day cooldown soak window");

        DotnetMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for mcr.microsoft.com/dotnet/*");
        NugetAspNetMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for Microsoft.AspNetCore.*");
        NugetEfCoreMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for Microsoft.EntityFrameworkCore*");
        NugetDotnetEfMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for dotnet-ef");
        NugetNpgsqlMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for Npgsql*");
        NugetXunitMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for xunit*");
        NugetTestSdkMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for Microsoft.NET.Test.Sdk");
        NugetArchUnitMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for TngTech.ArchUnitNET*");
        NugetCodeAnalysisMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for Microsoft.CodeAnalysis.*");
        NugetSonarMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for SonarAnalyzer.CSharp");
        NugetAnthropicMajorIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore version-update:semver-major for Anthropic*");
        ScePythonIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore semver-major and semver-minor bumps on python in /docker/sce/python (ADR-2327)");
        SceRIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore semver-major, semver-minor, and semver-patch bumps on r-base in /docker/sce/r");
        NugetSonarAnalyzerIgnoreRule().IsMatch(dependabot).Should().BeTrue(
            "dependabot.yml must ignore SonarAnalyzer.CSharp >= 10.38.0 until its exact-version licence exemption moves with it");
    }

    [Fact]
    public void Dependabot_IgnoresHaveUniqueDependencyVersionAndUpdateTypeCombinations()
    {
        string dependabot = File.ReadAllText(Path.Combine(Root, ".github", "dependabot.yml"));
        ValidateDependabotIgnoreUniqueness(dependabot).Should().BeEmpty(
            "Dependabot rejects duplicate (dependency-name, versions) or (dependency-name, update-types) ignore entries within an updates[] block");

        const string duplicateVersionsFixture = """
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
                ignore:
                  - dependency-name: "SonarAnalyzer.CSharp"
                    versions: [">= 10.38.0"]
                  - dependency-name: "OpenTelemetry*"
                    versions: [">= 1.21.0"]
                  - dependency-name: "SonarAnalyzer.CSharp"
                    versions: [">= 10.38.0"]
            """;

        ValidateDependabotIgnoreUniqueness(duplicateVersionsFixture).Should().ContainSingle()
            .Which.Should().Be(
                "The property '#/updates/0/ignore/2/versions' includes a duplicate. Ignores must have a unique combination of 'dependency-name' and 'versions'");

        const string duplicateUpdateTypesFixture = """
            version: 2
            updates:
              - package-ecosystem: "docker"
                directory: "/docker/sce/r"
                ignore:
                  - dependency-name: "r-base"
                    update-types:
                      [
                        "version-update:semver-major",
                        "version-update:semver-minor",
                      ]
                  - dependency-name: "r-base"
                    update-types: ["version-update:semver-minor"]
            """;

        ValidateDependabotIgnoreUniqueness(duplicateUpdateTypesFixture).Should().ContainSingle()
            .Which.Should().Be(
                "The property '#/updates/0/ignore/1/update-types' includes a duplicate. Ignores must have a unique combination of 'dependency-name' and 'update-types'");

        const string intraEntryDuplicateVersionsFixture = """
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
                ignore:
                  - dependency-name: "SonarAnalyzer.CSharp"
                    versions: [">= 10.38.0", ">= 10.38.0"]
            """;

        ValidateDependabotIgnoreUniqueness(intraEntryDuplicateVersionsFixture).Should().ContainSingle()
            .Which.Should().Be(
                "The property '#/updates/0/ignore/0/versions' includes a duplicate. Ignores must have a unique combination of 'dependency-name' and 'versions'");

        const string duplicateBareDependencyFixture = """
            version: 2
            updates:
              - package-ecosystem: "docker-compose"
                directory: "/docker"
                ignore:
                  - dependency-name: "postgres"
                  - dependency-name: "postgres"
            """;

        ValidateDependabotIgnoreUniqueness(duplicateBareDependencyFixture).Should().ContainSingle()
            .Which.Should().Be(
                "The property '#/updates/0/ignore/1/dependency-name' includes a duplicate.");

        const string duplicateTargetFixture = """
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
              - package-ecosystem: "nuget"
                directory: "/"
            """;

        ValidateDependabotIgnoreUniqueness(duplicateTargetFixture).Should().ContainSingle()
            .Which.Should().Be(
                "'#/updates/1' duplicates package-ecosystem 'nuget' and directory '/'.");

        const string distinctTargetBranchesFixture = """
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
                target-branch: "main"
              - package-ecosystem: "nuget"
                directory: "/"
                target-branch: "release/1.0"
            """;

        ValidateDependabotIgnoreUniqueness(distinctTargetBranchesFixture).Should().BeEmpty(
            "updates targeting distinct target-branch values on the same directory are valid in Dependabot v2");
    }

    [Fact]
    public void DependencyValidatorService_FailsClosedOnMalformedJsonAndPassesOnCleanWorkspace()
    {
        DependencyValidatorService.ValidateDependencies(Root).Should().Be(0,
            "HEAD manifests must pass JSON validation and client crypto checks");

        string emptyTemp = CreateTempDir();
        try
        {
            DependencyValidatorService.ValidateDependencies(emptyTemp).Should().Be(0,
                "isolated temporary fixtures without manifests must skip cleanly");
        }
        finally
        {
            Directory.Delete(emptyTemp, recursive: true);
        }

        AssertMalformedManifestFails("package.json", "{ \"devDependencies\": { ");
        AssertMalformedManifestFails("apps/web/package.json", "{ invalid json ");
        AssertMalformedManifestFails("packages/ui/package.json", """{ "dependencies": ["not-an-object"] }""");
        AssertMalformedManifestFails(".config/dotnet-tools.json", "{ \"tools\": ");
        AssertMalformedManifestFails(".config/dotnet-tools.json", """{ "version": 1, "isRoot": true }""");
        AssertMalformedManifestFails("packages/ui/package.json", """{ "dependencies": { "jose": "^5.0.0" } }""");
        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            """
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
                ignore:
                  - dependency-name: "SonarAnalyzer.CSharp"
                    versions: [">= 10.38.0"]
                  - dependency-name: "SonarAnalyzer.CSharp"
                    versions: [">= 10.38.0"]
            """);
        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            """
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
                ignore:
                  - dependency-name: "MassTransit*"
                    update-types: ["version-update:semver-major"]
                  - dependency-name: "MassTransit*"
                    update-types:
                      [
                        "version-update:semver-major",
                      ]
            """);
        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            """
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
                ignore:
                  - dependency-name: "SonarAnalyzer.CSharp"
                    versions: [">= 10.38.0", ">= 10.38.0"]
            """);
        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            """
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
              - package-ecosystem: "nuget"
                directory: "/"
            """);
        AssertMalformedManifestFails(
            ".github/dependabot.yaml",
            """
            version: 2
            updates:
              - package-ecosystem: "nuget"
                directory: "/"
                ignore:
                  - dependency-name: "Fluid.Core"
                  - dependency-name: "Fluid.Core"
            """);

        foreach (string testPackage in new[]
        {
            "axe-core",
            "@axe-core/playwright",
            "vitest",
            "@vue/test-utils",
            "jsdom",
            "fake-indexeddb",
            "msw",
        })
        {
            AssertMalformedManifestFails(
                "packages/ui/package.json",
                $$"""{ "dependencies": { "{{testPackage}}": "catalog:" } }""");
        }

        string cleanDevDepsDir = CreateTempDir();
        try
        {
            string pkgPath = Path.Combine(cleanDevDepsDir, "packages/ui/package.json");
            Directory.CreateDirectory(Path.GetDirectoryName(pkgPath)!);
            File.WriteAllText(
                pkgPath,
                """
                {
                  "devDependencies": {
                    "axe-core": "catalog:",
                    "@axe-core/playwright": "catalog:",
                    "vitest": "catalog:",
                    "@vue/test-utils": "catalog:",
                    "jsdom": "catalog:",
                    "fake-indexeddb": "catalog:",
                    "msw": "catalog:"
                  }
                }
                """);
            DependencyValidatorService.ValidateDependencies(cleanDevDepsDir).Should().Be(0,
                "test frameworks and assertion libraries are valid inside devDependencies");
        }
        finally
        {
            Directory.Delete(cleanDevDepsDir, recursive: true);
        }
    }

    [Fact]
    public void DependencyValidatorService_EnforcesMsBuildCohortsDependabotRulesAndPreCommitIndexBlobs()
    {
        AssertMalformedManifestFails("Directory.Build.props", "<Project><PropertyGroup>");
        AssertMalformedManifestFails("Directory.Packages.props", "<Project><ItemGroup>");

        string buildPropsContent = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));
        string packagesPropsContent = File.ReadAllText(Path.Combine(Root, "Directory.Packages.props"));
        string dependabotContent = File.ReadAllText(Path.Combine(Root, ".github", "dependabot.yml"));

        AssertMsBuildCohortMutationFails(
            buildPropsContent,
            packagesPropsContent.Replace(
                """<PackageVersion Include="Microsoft.AspNetCore.OpenApi" Version="$(DotNetServicingVersion)" />""",
                """<PackageVersion Include="Microsoft.AspNetCore.OpenApi" Version="11.0.0" />""",
                StringComparison.Ordinal));

        AssertMsBuildCohortMutationFails(
            buildPropsContent,
            packagesPropsContent.Replace(
                "TngTech.ArchUnitNET.xUnitV3",
                "TngTech.ArchUnitNET.xUnit",
                StringComparison.Ordinal));

        string currentXunitV3Version = XDocument.Parse(packagesPropsContent)
            .Descendants("PackageVersion")
            .Single(e => string.Equals(e.Attribute("Include")?.Value, "xunit.v3", StringComparison.Ordinal))
            .Attribute("Version")!.Value;
        string mismatchedXunitV3Version = string.Equals(currentXunitV3Version, "4.0.0", StringComparison.Ordinal)
            ? "4.0.1"
            : "4.0.0";
        string xunitV3Element = $"""<PackageVersion Include="xunit.v3" Version="{currentXunitV3Version}" />""";
        string splitXunitPackages = packagesPropsContent.Replace(
            xunitV3Element,
            $"""
            {xunitV3Element}
            <PackageVersion Include="xunit.v3.assert" Version="{mismatchedXunitV3Version}" />
            """,
            StringComparison.Ordinal);
        splitXunitPackages.Should().NotBe(packagesPropsContent, "split xunit.v3 mutation fixture must modify Directory.Packages.props");
        AssertMsBuildCohortMutationFails(buildPropsContent, splitXunitPackages);

        AssertMsBuildCohortMutationFails(
            buildPropsContent,
            packagesPropsContent.Replace(
                """<PackageVersion Include="Npgsql" Version="$(NpgsqlVersion)" />""",
                """<PackageVersion Include="Npgsql" Version="11.0.0" />""",
                StringComparison.Ordinal));

        AssertMsBuildCohortMutationFails(
            buildPropsContent,
            packagesPropsContent.Replace(
                """<PackageVersion Include="Npgsql.EntityFrameworkCore.PostgreSQL" Version="$(NpgsqlVersion)" />""",
                """<PackageVersion Include="Npgsql.EntityFrameworkCore.PostgreSQL" Version="11.0.0" />""",
                StringComparison.Ordinal));

        string missingNpgsqlPropBuildProps = NpgsqlVersionElement().Replace(buildPropsContent, string.Empty);
        missingNpgsqlPropBuildProps.Should().NotBe(buildPropsContent);
        AssertMsBuildCohortMutationFails(missingNpgsqlPropBuildProps, packagesPropsContent);

        string dockerfileContent = File.ReadAllText(Path.Combine(Root, "docker", "Dockerfile.dotnet"));
        string hardcodedDockerfile = dockerfileContent.Replace(
            "dotnet-ef --version \"${ef_version}\"",
            "dotnet-ef --version 11.0.0",
            StringComparison.Ordinal);
        hardcodedDockerfile.Should().NotBe(dockerfileContent, "hardcoded dotnet-ef mutation fixture must modify docker/Dockerfile.dotnet");
        AssertDockerfileMutationFails(buildPropsContent, hardcodedDockerfile);

        string missingCopyDockerfile = dockerfileContent.Replace(
            "COPY .config/dotnet-tools.json .config/dotnet-tools.json",
            string.Empty,
            StringComparison.Ordinal);
        missingCopyDockerfile.Should().NotBe(dockerfileContent, "missing COPY mutation fixture must modify docker/Dockerfile.dotnet");
        AssertDockerfileMutationFails(buildPropsContent, missingCopyDockerfile);

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace("dotnet-testing:", "legacy-testing-group:", StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace("          - \"Npgsql*\"\n", string.Empty, StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "- dependency-name: \"Npgsql*\"\n        update-types: [\"version-update:semver-major\"]",
                string.Empty,
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "- dependency-name: \"Anthropic*\"\n        update-types: [\"version-update:semver-major\"]",
                string.Empty,
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "- dependency-name: \"postgres\"",
                "- dependency-name: \"postgres\"\n        update-types: [\"version-update:semver-major\"]",
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "- dependency-name: \"postgres\"",
                "- dependency-name: \"postgres\"\n      - dependency-name: \"postgres\"",
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent + """

              - package-ecosystem: "github-actions"
                directory: "/"
                schedule:
                  interval: "weekly"
            """);

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace("          - \"dotnet-ef\"\n", string.Empty, StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "      nuget-other:\n        patterns:\n          - \"*\"\n",
                string.Empty,
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "      npm-other:\n        patterns:\n          - \"*\"\n",
                string.Empty,
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "    groups:\n      compose-images:\n        patterns:\n          - \"*\"\n",
                string.Empty,
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "    groups:\n      github-actions:\n        patterns:\n          - \"*\"",
                string.Empty,
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent
                .Replace("      nuget-other:\n        patterns:\n          - \"*\"\n", string.Empty, StringComparison.Ordinal)
                .Replace(
                    "      dotnet-11-servicing:",
                    "      nuget-other:\n        patterns:\n          - \"*\"\n      dotnet-11-servicing:",
                    StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "      typescript-eslint:",
                "      early-catchall:\n        patterns:\n          - \"*\"\n      typescript-eslint:",
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "      nuget-other:\n        patterns:\n          - \"*\"",
                "      nuget-other:\n        patterns:\n          - \"*\"\n        exclude-patterns:\n          - \"Serilog*\"",
                StringComparison.Ordinal));

        // One NuGet group per cohort is what kept Dependabot's job from ever reaching nuget-other.
        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace(
                "      nuget-other:\n",
                string.Concat(new[] { "opentelemetry", "masstransit", "fluentvalidation" }
                    .Select(name => $"      {name}:\n        patterns:\n          - \"{name}*\"\n")) + "      nuget-other:\n",
                StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace("    open-pull-requests-limit: 2\n", string.Empty, StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace("    open-pull-requests-limit: 2", "    open-pull-requests-limit: 0", StringComparison.Ordinal));

        AssertMalformedManifestFails(
            ".github/dependabot.yml",
            dependabotContent.Replace("    open-pull-requests-limit: 2", "    open-pull-requests-limit: 9", StringComparison.Ordinal));

        VerifyPreCommitIndexValidation(buildPropsContent, packagesPropsContent, dependabotContent);
    }

    [Fact]
    public void DependencyValidatorService_RejectsDeadNuGetPinsOrphanedTransitiveOverridesAndUnusedPackageReferences()
    {
        string buildPropsContent = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));

        const string basePackagesProps = """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                <CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Microsoft.AspNetCore.OpenApi" Version="$(DotNetServicingVersion)" />
                <PackageVersion Include="Microsoft.CodeAnalysis.BannedApiAnalyzers" Version="3.11.0-beta1.24605.2" />
                <PackageVersion Include="Microsoft.CodeAnalysis.NetAnalyzers" Version="10.0.100" />
                <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="18.0.1" />
                <PackageVersion Include="SonarAnalyzer.CSharp" Version="10.6.0.109712" />
                <PackageVersion Include="SSH.NET" Version="2025.1.0" />
                <PackageVersion Include="Testcontainers.PostgreSql" Version="4.11.0" />
                <PackageVersion Include="xunit.v3" Version="4.0.3" />
              </ItemGroup>
            </Project>
            """;

        string tempDir = CreateTempDir();
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "Directory.Build.props"), buildPropsContent);
            File.WriteAllText(Path.Combine(tempDir, "Directory.Packages.props"), basePackagesProps);

            Directory.CreateDirectory(Path.Combine(tempDir, "apps/sample/src"));
            File.WriteAllText(
                Path.Combine(tempDir, "apps/sample/src/Sample.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk.Web">
                  <ItemGroup>
                    <PackageReference Include="Microsoft.AspNetCore.OpenApi" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(
                Path.Combine(tempDir, "apps/sample/src/Program.cs"),
                """
                using Microsoft.AspNetCore.Builder;
                var app = WebApplication.CreateBuilder(args).Build();
                app.MapGet("/api/items", () => "ok");
                app.Run();
                """);

            Directory.CreateDirectory(Path.Combine(tempDir, "tests/Sample.Tests"));
            File.WriteAllText(
                Path.Combine(tempDir, "tests/Sample.Tests/Sample.Tests.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <IsTestProject>true</IsTestProject>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" />
                    <PackageReference Include="Testcontainers.PostgreSql" />
                    <PackageReference Include="xunit.v3" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(
                Path.Combine(tempDir, "tests/Sample.Tests/PostgresTests.cs"),
                """
                using Testcontainers.PostgreSql;
                using Xunit;
                namespace Sample.Tests;
                public sealed class PostgresTests
                {
                    [Fact]
                    public void BuildsContainer() => _ = new PostgreSqlBuilder();
                }
                """);

            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(0,
                "active PackageVersion pins, parent-backed SSH.NET transitive override, Minimal API OpenApi host, and test SDK references must pass");

            // 1. Dead central NuGet pin (e.g., nClam) with zero PackageReference consumers must fail closed.
            File.WriteAllText(
                Path.Combine(tempDir, "Directory.Packages.props"),
                basePackagesProps.Replace(
                    """<PackageVersion Include="Microsoft.NET.Test.Sdk" Version="18.0.1" />""",
                    """
                    <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="18.0.1" />
                    <PackageVersion Include="nClam" Version="9.0.0" />
                    """,
                    StringComparison.Ordinal));
            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "unreferenced NuGet PackageVersion pins in Directory.Packages.props must fail closed");
            File.WriteAllText(Path.Combine(tempDir, "Directory.Packages.props"), basePackagesProps);

            // 2. Orphaned preserved transitive pin (SSH.NET when Testcontainers.PostgreSql has no consumer) must fail closed.
            File.WriteAllText(
                Path.Combine(tempDir, "Directory.Packages.props"),
                basePackagesProps.Replace(
                    """<PackageVersion Include="Testcontainers.PostgreSql" Version="4.11.0" />""",
                    string.Empty,
                    StringComparison.Ordinal));
            File.WriteAllText(
                Path.Combine(tempDir, "tests/Sample.Tests/Sample.Tests.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" />
                    <PackageReference Include="xunit.v3" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(
                Path.Combine(tempDir, "tests/Sample.Tests/PostgresTests.cs"),
                """
                using Xunit;
                namespace Sample.Tests;
                public sealed class PostgresTests { [Fact] public void Runs() { } }
                """);
            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "preserved transitive override SSH.NET without an active Testcontainers.PostgreSql consumer must fail closed");

            // Restore clean baseline before testing unused PackageReference detection.
            File.WriteAllText(Path.Combine(tempDir, "Directory.Packages.props"), basePackagesProps);
            File.WriteAllText(
                Path.Combine(tempDir, "tests/Sample.Tests/Sample.Tests.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" />
                    <PackageReference Include="Testcontainers.PostgreSql" />
                    <PackageReference Include="xunit.v3" />
                  </ItemGroup>
                </Project>
                """);

            // 3. Package name / API tokens mentioned ONLY inside C# comments and string literals must still fail closed!
            File.WriteAllText(
                Path.Combine(tempDir, "tests/Sample.Tests/PostgresTests.cs"),
                """
                // using Testcontainers.PostgreSql; PostgreSqlBuilder
                /* PostgreSqlContainer */
                using Xunit;
                namespace Sample.Tests;
                public sealed class PostgresTests
                {
                    [Fact]
                    public void OnlyInLiterals() => _ = "Testcontainers.PostgreSql PostgreSqlBuilder";
                }
                """);
            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "unused PackageReference items mentioned only in C# comments or string literals must fail closed");

            File.WriteAllText(
                Path.Combine(tempDir, "tests/Sample.Tests/PostgresTests.cs"),
                """
                using Testcontainers.PostgreSql;
                using Xunit;
                namespace Sample.Tests;
                public sealed class PostgresTests
                {
                    [Fact]
                    public void BuildsContainer() => _ = new PostgreSqlBuilder();
                }
                """);

            // 4. Health-probe-only host retaining Microsoft.AspNetCore.OpenApi without endpoints or OpenAPI registration must fail closed.
            File.WriteAllText(
                Path.Combine(tempDir, "apps/sample/src/Program.cs"),
                """
                using Microsoft.AspNetCore.Builder;
                var app = WebApplication.CreateBuilder(args).Build();
                // app.MapGet("/commented-out", () => "ignored");
                const string note = "MapOpenApi AddOpenApi";
                app.MapCadenceHealthAndStatusEndpoints("Sample", "sample", note, "ok");
                app.Run();
                """);
            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "health-probe-only hosts without OpenAPI registration or Minimal API endpoints must reject Microsoft.AspNetCore.OpenApi");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void DependencyValidatorService_RejectsUnusedNpmDependenciesLockfilePeerSplitsAndUnratchetedMultiVersionFamilies()
    {
        const string workspaceYaml = """
            packages:
              - "apps/*"
            catalog:
              typescript: ^6.0.3
              vite: ^8.0.0
            """;

        const string rootPackageJson = """
            {
              "name": "fixture-root",
              "private": true,
              "scripts": {
                "build": "vite build"
              },
              "devDependencies": {
                "typescript": "catalog:",
                "vite": "catalog:"
              },
              "pnpm": {
                "overrides": {
                  "vitepress>vite": "^6.4.6"
                }
              }
            }
            """;

        const string cleanLockfile = """
            lockfileVersion: '9.0'

            catalogs:
              default:
                typescript:
                  specifier: ^6.0.3
                  version: 6.0.3
                vite:
                  specifier: ^8.0.0
                  version: 8.0.8

            overrides:
              vitepress>vite: ^6.4.6

            importers:

              .:
                devDependencies:
                  typescript:
                    specifier: catalog:
                    version: 6.0.3
                  vite:
                    specifier: catalog:
                    version: 8.0.8

            packages:

              '@typescript-eslint/parser@8.73.0':
                resolution: {integrity: sha512-stub}

              typescript@6.0.3:
                resolution: {integrity: sha512-stub}

              vite@6.4.6:
                resolution: {integrity: sha512-stub}

              vite@8.0.8:
                resolution: {integrity: sha512-stub}

              vitepress@1.6.4:
                resolution: {integrity: sha512-stub}

            snapshots:

              '@typescript-eslint/parser@8.73.0(typescript@6.0.3)':
                dependencies:
                  typescript: 6.0.3

              typescript@6.0.3: {}

              vite@6.4.6: {}

              vite@8.0.8: {}

              vitepress@1.6.4(vite@6.4.6):
                dependencies:
                  vite: 6.4.6
            """;

        string tempGit = CreateTempDir();
        try
        {
            RunGit(tempGit, "init", "-q", "-b", "main");
            RunGit(tempGit, "config", "user.email", "fixture@example.invalid");
            RunGit(tempGit, "config", "user.name", "Fixture");
            RunGit(tempGit, "config", "commit.gpgsign", "false");

            File.WriteAllText(Path.Combine(tempGit, "pnpm-workspace.yaml"), workspaceYaml);
            File.WriteAllText(Path.Combine(tempGit, "package.json"), rootPackageJson);
            File.WriteAllText(Path.Combine(tempGit, "tsconfig.json"), """{ "compilerOptions": { "strict": true } }""");
            File.WriteAllText(Path.Combine(tempGit, "pnpm-lock.yaml"), cleanLockfile);
            Directory.CreateDirectory(Path.Combine(tempGit, "baselines/dependencies"));
            File.WriteAllText(Path.Combine(tempGit, "baselines/dependencies/pnpm-multi-version-families.baseline.txt"), "vite\n");
            Directory.CreateDirectory(Path.Combine(tempGit, "apps/web/src"));
            File.WriteAllText(Path.Combine(tempGit, "apps/web/src/main.ts"), "export const ready = true;\n");

            DependencyValidatorService.ValidateDependencies(tempGit).Should().Be(0,
                "active npm dependencies, aligned catalog peers, scoped overrides, and ratcheted multi-version families must pass");

            // 1. Unused npm package mentioned ONLY in JS comments or prose string literals must fail closed.
            File.WriteAllText(
                Path.Combine(tempGit, "package.json"),
                rootPackageJson.Replace(
                    "\"vite\": \"catalog:\"",
                    "\"vite\": \"catalog:\",\n    \"concurrently\": \"^9.1.2\"",
                    StringComparison.Ordinal));
            File.WriteAllText(
                Path.Combine(tempGit, "apps/web/src/main.ts"),
                """
                // import "concurrently";
                export const note = "processes tasks concurrently without importing the package";
                """);
            DependencyValidatorService.ValidateDependencies(tempGit).Should().Be(1,
                "unused package.json dependencies mentioned only in comments or prose strings must fail closed");

            // Restore clean package.json.
            File.WriteAllText(Path.Combine(tempGit, "package.json"), rootPackageJson);

            // 2. Catalog peer split (typescript@7.0.2 alongside catalog typescript@6.0.3) must fail closed.
            string peerSplitLockfile = cleanLockfile
                .Replace(
                    "'@typescript-eslint/parser@8.73.0(typescript@6.0.3)':",
                    "'@typescript-eslint/parser@8.73.0(typescript@7.0.2)':",
                    StringComparison.Ordinal)
                .Replace(
                    "    dependencies:\n      typescript: 6.0.3",
                    "    dependencies:\n      typescript: 7.0.2",
                    StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(tempGit, "pnpm-lock.yaml"), peerSplitLockfile);
            DependencyValidatorService.ValidateDependencies(tempGit).Should().Be(1,
                "pnpm-lock.yaml peer snapshots drifting from catalog versions without a scoped override must fail closed");

            // 3. Unratcheted multi-version family in pnpm-lock.yaml must fail closed.
            string unratchetedFamilyLockfile = cleanLockfile.Replace(
                "  vitepress@1.6.4:\n    resolution: {integrity: sha512-stub}",
                "  magic-string@0.30.1:\n    resolution: {integrity: sha512-stub}\n\n  magic-string@0.30.2:\n    resolution: {integrity: sha512-stub}\n\n  vitepress@1.6.4:\n    resolution: {integrity: sha512-stub}",
                StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(tempGit, "pnpm-lock.yaml"), unratchetedFamilyLockfile);
            DependencyValidatorService.ValidateDependencies(tempGit).Should().Be(1,
                "introducing a new multi-version package family in pnpm-lock.yaml outside the ratchet baseline must fail closed");

            // 4. Stale resolved entry left in pnpm-multi-version-families.baseline.txt must fail closed (enforcing shrink-only updates).
            File.WriteAllText(Path.Combine(tempGit, "pnpm-lock.yaml"), cleanLockfile);
            File.WriteAllText(
                Path.Combine(tempGit, "baselines/dependencies/pnpm-multi-version-families.baseline.txt"),
                "typescript\nvite\n");
            DependencyValidatorService.ValidateDependencies(tempGit).Should().Be(1,
                "stale single-version entries in pnpm-multi-version-families.baseline.txt must fail closed so resolved families are pruned");

            // 5. Pre-commit validation must catch staged pnpm-lock.yaml peer drift even when the working tree is clean.
            File.WriteAllText(Path.Combine(tempGit, "baselines/dependencies/pnpm-multi-version-families.baseline.txt"), "vite\n");
            RunGit(tempGit, "add", ".");
            RunGit(tempGit, "commit", "-q", "-m", "clean npm baseline");

            File.WriteAllText(Path.Combine(tempGit, "pnpm-lock.yaml"), peerSplitLockfile);
            RunGit(tempGit, "add", "pnpm-lock.yaml");
            File.WriteAllText(Path.Combine(tempGit, "pnpm-lock.yaml"), cleanLockfile);

            using var indexReader = GitIndexReader.TryOpen(tempGit)!;
            indexReader.Should().NotBeNull();
            DependencyValidatorService.ValidateDependencies(tempGit, preCommit: true, indexReader: indexReader).Should().Be(1,
                "pre-commit mode must inspect staged pnpm-lock.yaml blobs via GitIndexReader");
        }
        finally
        {
            foreach (var file in new DirectoryInfo(tempGit).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                file.Attributes = FileAttributes.Normal;
            }

            Directory.Delete(tempGit, recursive: true);
        }
    }

    [Fact]
    public void DependencyValidatorService_EnforcesAlphabeticalPackageVersionOrder_AndRejectsLegacySlnManifest()
    {
        string buildPropsContent = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));

        const string sortedPackagesProps = """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                <CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Anthropic" Version="13.14.0" />
                <PackageVersion Include="AWSSDK.S3" Version="4.0.104.12" />
                <PackageVersion Include="coverlet.collector" Version="10.1.1" />
                <PackageVersion Include="xunit.runner.visualstudio" Version="4.0.1" />
                <PackageVersion Include="xunit.v3" Version="4.0.3" />
              </ItemGroup>
            </Project>
            """;

        const string unsortedPackagesProps = """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                <CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Anthropic" Version="13.14.0" />
                <PackageVersion Include="xunit.v3" Version="4.0.3" />
                <PackageVersion Include="xunit.runner.visualstudio" Version="4.0.1" />
              </ItemGroup>
            </Project>
            """;

        string tempDir = CreateTempDir();
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "Directory.Build.props"), buildPropsContent);
            File.WriteAllText(Path.Combine(tempDir, "Directory.Packages.props"), sortedPackagesProps);

            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(0,
                "globally sorted Directory.Packages.props entries must pass alphabetical ordering validation");

            File.WriteAllText(Path.Combine(tempDir, "Directory.Packages.props"), unsortedPackagesProps);
            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "out-of-order <PackageVersion> entries in Directory.Packages.props must fail closed");

            // Unrelated packages may reach the same number, but one family repeating a literal needs a cohort property.
            File.WriteAllText(
                Path.Combine(tempDir, "Directory.Packages.props"),
                sortedPackagesProps.Replace("\"4.0.104.12\"", "\"10.1.1\"", StringComparison.Ordinal));
            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(0,
                "unrelated packages that share a version by coincidence must not fail a dependency bump");

            File.WriteAllText(
                Path.Combine(tempDir, "Directory.Packages.props"),
                sortedPackagesProps.Replace(
                    "<PackageVersion Include=\"coverlet.collector\" Version=\"10.1.1\" />",
                    "<PackageVersion Include=\"AWSSDK.SQS\" Version=\"4.0.104.12\" />",
                    StringComparison.Ordinal));
            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "one package family repeating a literal version must extract a shared cohort property");

            File.WriteAllText(Path.Combine(tempDir, "Directory.Packages.props"), sortedPackagesProps);

            // Re-introducing legacy Cadence.sln (either alone or alongside Cadence.slnx) must fail closed.
            string legacySlnPath = Path.Combine(tempDir, "Cadence.sln");
            File.WriteAllText(legacySlnPath, "Microsoft Visual Studio Solution File, Format Version 12.00\n");
            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "legacy Cadence.sln without Cadence.slnx must fail closed");

            File.WriteAllText(Path.Combine(tempDir, "Cadence.slnx"), "<Solution />\n");
            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "co-existing legacy Cadence.sln alongside Cadence.slnx must fail closed");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void AssertMsBuildCohortMutationFails(string buildPropsContent, string mutatedPackagesPropsContent)
    {
        string tempDir = CreateTempDir();
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "Directory.Build.props"), buildPropsContent);
            File.WriteAllText(Path.Combine(tempDir, "Directory.Packages.props"), mutatedPackagesPropsContent);

            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "DependencyValidatorService must fail closed when Directory.Packages.props violates MSBuild cohort or xUnit v3 rules");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void AssertDockerfileMutationFails(string buildPropsContent, string mutatedDockerfileContent)
    {
        string tempDir = CreateTempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "docker"));
            File.WriteAllText(Path.Combine(tempDir, "Directory.Build.props"), buildPropsContent);
            File.WriteAllText(Path.Combine(tempDir, "docker", "Dockerfile.dotnet"), mutatedDockerfileContent);

            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                "DependencyValidatorService must fail closed when docker/Dockerfile.dotnet hardcodes dotnet-ef or omits .config/dotnet-tools.json derivation");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void VerifyPreCommitIndexValidation(
        string buildPropsContent,
        string packagesPropsContent,
        string dependabotContent)
    {
        string tempGit = CreateTempDir();
        try
        {
            RunGit(tempGit, "init", "-q", "-b", "main");
            RunGit(tempGit, "config", "user.email", "fixture@example.invalid");
            RunGit(tempGit, "config", "user.name", "Fixture");
            RunGit(tempGit, "config", "commit.gpgsign", "false");

            Directory.CreateDirectory(Path.Combine(tempGit, ".github"));
            File.WriteAllText(Path.Combine(tempGit, "Directory.Build.props"), buildPropsContent);
            File.WriteAllText(Path.Combine(tempGit, "Directory.Packages.props"), packagesPropsContent);
            File.WriteAllText(Path.Combine(tempGit, ".github", "dependabot.yml"), dependabotContent);
            RunGit(tempGit, "add", "Directory.Build.props", "Directory.Packages.props", ".github/dependabot.yml");
            RunGit(tempGit, "commit", "-q", "-m", "baseline manifests");

            string driftedPackages = packagesPropsContent.Replace(
                "TngTech.ArchUnitNET.xUnitV3",
                "TngTech.ArchUnitNET.xUnit",
                StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(tempGit, "Directory.Packages.props"), driftedPackages);
            RunGit(tempGit, "add", "Directory.Packages.props");

            // Restore the working-tree copy to clean content so only the staged Git index blob contains the drift.
            File.WriteAllText(Path.Combine(tempGit, "Directory.Packages.props"), packagesPropsContent);

            using (var reader = GitIndexReader.TryOpen(tempGit)!)
            {
                reader.Should().NotBeNull();
                DependencyValidatorService.ValidateDependencies(
                    tempGit,
                    preCommit: true,
                    indexReader: reader).Should().Be(1,
                    "pre-commit dependency validation must inspect staged Git index blobs even when no C# files are staged and working-tree files are clean");
            }

            RunGit(tempGit, "add", "Directory.Packages.props");

            string duplicateDependabot = dependabotContent.Replace(
                "- dependency-name: \"SonarAnalyzer.CSharp\"\n        versions: [\">= 10.38.0\"]",
                "- dependency-name: \"SonarAnalyzer.CSharp\"\n        versions: [\">= 10.38.0\"]\n      - dependency-name: \"SonarAnalyzer.CSharp\"\n        versions: [\">= 10.38.0\"]",
                StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(tempGit, ".github", "dependabot.yml"), duplicateDependabot);
            RunGit(tempGit, "add", ".github/dependabot.yml");
            File.WriteAllText(Path.Combine(tempGit, ".github", "dependabot.yml"), dependabotContent);

            using (var dependabotReader = GitIndexReader.TryOpen(tempGit)!)
            {
                dependabotReader.Should().NotBeNull();
                DependencyValidatorService.ValidateDependencies(
                    tempGit,
                    preCommit: true,
                    indexReader: dependabotReader).Should().Be(1,
                    "pre-commit dependency validation must fail closed on duplicate ignore rules in staged .github/dependabot.yml blobs");
            }

            string misorderedCatchAllDependabot = dependabotContent
                .Replace("      npm-other:\n        patterns:\n          - \"*\"\n", string.Empty, StringComparison.Ordinal)
                .Replace(
                    "      typescript-eslint:",
                    "      npm-other:\n        patterns:\n          - \"*\"\n      typescript-eslint:",
                    StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(tempGit, ".github", "dependabot.yml"), misorderedCatchAllDependabot);
            RunGit(tempGit, "add", ".github/dependabot.yml");
            File.WriteAllText(Path.Combine(tempGit, ".github", "dependabot.yml"), dependabotContent);

            using (var misorderedReader = GitIndexReader.TryOpen(tempGit)!)
            {
                misorderedReader.Should().NotBeNull();
                DependencyValidatorService.ValidateDependencies(
                    tempGit,
                    preCommit: true,
                    indexReader: misorderedReader).Should().Be(1,
                    "pre-commit dependency validation must reject catch-all '*' groups placed before cohort groups in staged .github/dependabot.yml blobs");
            }

            string excessiveLimitsDependabot = dependabotContent.Replace(
                "    open-pull-requests-limit: 2",
                "    open-pull-requests-limit: 9",
                StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(tempGit, ".github", "dependabot.yml"), excessiveLimitsDependabot);
            RunGit(tempGit, "add", ".github/dependabot.yml");
            File.WriteAllText(Path.Combine(tempGit, ".github", "dependabot.yml"), dependabotContent);

            using (var limitReader = GitIndexReader.TryOpen(tempGit)!)
            {
                limitReader.Should().NotBeNull();
                DependencyValidatorService.ValidateDependencies(
                    tempGit,
                    preCommit: true,
                    indexReader: limitReader).Should().Be(1,
                    "pre-commit dependency validation must fail closed when staged .github/dependabot.yml open-pull-requests-limit sum exceeds 20");
            }

            RunGit(tempGit, "add", ".github/dependabot.yml");
            using var cleanReader = GitIndexReader.TryOpen(tempGit)!;
            cleanReader.Should().NotBeNull();
            DependencyValidatorService.ValidateDependencies(
                tempGit,
                preCommit: true,
                indexReader: cleanReader).Should().Be(0,
                "pre-commit dependency validation must pass when staged manifests satisfy all cohort rules");
        }
        finally
        {
            foreach (var file in new DirectoryInfo(tempGit).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                file.Attributes = FileAttributes.Normal;
            }

            Directory.Delete(tempGit, recursive: true);
        }
    }

    private static void RunGit(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        string stderr = process.StandardError.ReadToEnd();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, $"git {string.Join(' ', args)} failed: {stderr}");
    }

    private static void AssertMalformedManifestFails(string relativePath, string content)
    {
        string tempDir = CreateTempDir();
        try
        {
            string fullPath = Path.Combine(tempDir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content);

            DependencyValidatorService.ValidateDependencies(tempDir).Should().Be(1,
                $"DependencyValidatorService must fail closed on invalid manifest '{relativePath}'");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static (int ExitCode, string Output) RunSkewProbeBuild(string injectedItemsXml)
    {
        string tempDir = CreateTempDir();
        try
        {
            string propsPath = Path.Combine(Root, "Directory.Build.props");
            string targetsPath = Path.Combine(Root, "Directory.Build.targets");
            string csproj = $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="{propsPath}" />
                  <PropertyGroup>
                    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
                    <RunAnalyzers>false</RunAnalyzers>
                    <GenerateDocumentationFile>false</GenerateDocumentationFile>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Remove="Microsoft.CodeAnalysis.NetAnalyzers" />
                    <PackageReference Remove="SonarAnalyzer.CSharp" />
                    <PackageReference Remove="Microsoft.CodeAnalysis.BannedApiAnalyzers" />
                  </ItemGroup>
                  <Import Project="{targetsPath}" />
                  <Target Name="InjectSkewFixture" BeforeTargets="ValidateDependencyAlignment">
                    <ItemGroup>
                      {injectedItemsXml}
                    </ItemGroup>
                  </Target>
                </Project>
                """;

            File.WriteAllText(Path.Combine(tempDir, "Directory.Build.props"), "<Project />");
            File.WriteAllText(Path.Combine(tempDir, "Directory.Build.targets"), "<Project />");
            File.WriteAllText(Path.Combine(tempDir, "Directory.Packages.props"), "<Project />");
            string projectFile = Path.Combine(tempDir, "SkewProbe.csproj");
            File.WriteAllText(projectFile, csproj);
            File.WriteAllText(Path.Combine(tempDir, "Probe.cs"), "namespace SkewProbe; public static class Probe { }\n");

            var psi = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = tempDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
            psi.Environment["UseSharedCompilation"] = "false";
            psi.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
            psi.ArgumentList.Add("msbuild");
            psi.ArgumentList.Add(projectFile);
            psi.ArgumentList.Add("-t:ValidateDependencyAlignment");
            psi.ArgumentList.Add("-nodeReuse:false");
            psi.ArgumentList.Add("-nologo");

            using var process = Process.Start(psi)!;
            var stderrTask = process.StandardError.ReadToEndAsync();
            string stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            string stderr = stderrTask.GetAwaiter().GetResult();
            return (process.ExitCode, stdout + "\n" + stderr);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string CreateTempDir()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cadence-dep-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string ReadMsBuildProperty(XDocument doc, string propertyName) =>
        doc.Descendants(propertyName).FirstOrDefault()?.Value
        ?? throw new InvalidOperationException($"Missing MSBuild property '{propertyName}' in Directory.Build.props.");

    private static Dictionary<string, string> ReadPnpmCatalog(string workspaceYamlPath)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        bool inCatalog = false;

        foreach (string line in File.ReadAllLines(workspaceYamlPath))
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            if (!char.IsWhiteSpace(line[0]))
            {
                inCatalog = string.Equals(line.Trim(), "catalog:", StringComparison.Ordinal);
                continue;
            }

            if (!inCatalog)
            {
                continue;
            }

            int colonIndex = line.IndexOf(':', StringComparison.Ordinal);
            if (colonIndex <= 0)
            {
                continue;
            }

            string key = line[..colonIndex].Trim().Trim('"', '\'');
            string value = line[(colonIndex + 1)..].Trim().Trim('"', '\'');
            entries[key] = value;
        }

        return entries;
    }

    private static List<string> DiscoverWorkspacePackageJsonPaths()
    {
        var result = new List<string> { Path.Combine(Root, "package.json") };
        foreach (string container in new[] { "apps", "packages" })
        {
            foreach (string dir in Directory.GetDirectories(Path.Combine(Root, container)).OrderBy(d => d, StringComparer.Ordinal))
            {
                string pkg = Path.Combine(dir, "package.json");
                if (File.Exists(pkg))
                {
                    result.Add(pkg);
                }
            }
        }

        return result;
    }

    [Fact]
    public void SlimmedDockerfiles_ExcludePythonInDotnetDevcontainer_CompilersAndPipInScePython_AndDevHeadersInSceR()
    {
        string dotnetDockerfile = File.ReadAllText(Path.Combine(Root, "docker", "Dockerfile.dotnet"));
        dotnetDockerfile.Should().NotContain("python3")
            .And.NotContain("python3-venv");

        string pythonDockerfile = File.ReadAllText(Path.Combine(Root, "docker", "sce", "python", "Dockerfile"));
        int lastFromIndex = pythonDockerfile.LastIndexOf("\nFROM ", StringComparison.Ordinal);
        lastFromIndex.Should().BeGreaterThan(0, "docker/sce/python/Dockerfile must use a multi-stage build");

        string builderStage = pythonDockerfile[..lastFromIndex];
        string runtimeStage = pythonDockerfile[(lastFromIndex + 1)..];

        foreach (string pkg in new[]
        {
            "pandas==3.1.1",
            "numpy==2.5.5",
            "scipy==1.18.1",
            "polars==2.1.0",
            "scikit-learn==1.9.1",
            "statsmodels==0.15.0",
            "matplotlib==3.11.2",
            "seaborn==0.13.2",
        })
        {
            builderStage.Should().Contain(pkg, $"SCE Python builder stage must pre-install {pkg}");
        }

        runtimeStage.Should().Contain("COPY --from=builder")
            .And.Contain("python3 -m pip uninstall -y pip")
            .And.Contain("USER sce")
            .And.NotContain("build-essential")
            .And.NotContain("pip install")
            .And.NotContain("urllib3")
            .And.NotContain("msgpack");

        string rDockerfile = File.ReadAllText(Path.Combine(Root, "docker", "sce", "r", "Dockerfile"));
        rDockerfile.Should().NotContain("libcurl4-openssl-dev")
            .And.NotContain("libssl-dev")
            .And.NotContain("libxml2-dev")
            .And.Contain("USER sce");
    }

    [GeneratedRegex(@"<TargetFramework>net(\d+)\.\d+</TargetFramework>")]
    private static partial Regex TargetFrameworkMajor();

    [GeneratedRegex(@"^FROM mcr\.microsoft\.com/dotnet/(?<repo>sdk|aspnet):(?<major>\d+)\.\d+\.\d+@sha256:(?<digest>[0-9a-f]{64})\b", RegexOptions.Multiline)]
    private static partial Regex DotnetBaseImage();

    [GeneratedRegex(@"dotnet-ef\s+--version\s+(?<version>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)\b")]
    private static partial Regex DotnetEfHardcodedVersion();

    [GeneratedRegex(@"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$")]
    private static partial Regex SemverVersion();

    [GeneratedRegex(@"<NpgsqlVersion>[^<]+</NpgsqlVersion>")]
    private static partial Regex NpgsqlVersionElement();

    [GeneratedRegex(@"^FROM python:(?<version>\d+\.\d+)-slim@sha256:[0-9a-f]{64}(?:\s+AS\s+[A-Za-z0-9_-]+)?\s*$", RegexOptions.Multiline)]
    private static partial Regex ScePythonBaseImage();

    [GeneratedRegex(@"^FROM r-base:(?<version>\d+\.\d+\.\d+)@sha256:[0-9a-f]{64}\s*$", RegexOptions.Multiline)]
    private static partial Regex SceRBaseImage();

    [GeneratedRegex(@"^\s*FROM\s+(?:--platform=\S+\s+)?(?<image>\S+)(?:\s+AS\s+(?<alias>\S+))?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex FromInstruction();

    [GeneratedRegex(@"^[^\s:@]+:[^\s@]+@sha256:[0-9a-f]{64}$")]
    private static partial Regex Sha256PinnedImage();

    [GeneratedRegex(@"^\s*image:\s*(?<image>\S+)", RegexOptions.Multiline)]
    private static partial Regex ComposeImageLine();

    [GeneratedRegex(@"^\s*USER\s+(?<user>\S+)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex UserInstruction();

    [GeneratedRegex(@"^\s*dockerfile:\s*docker/Dockerfile\.dotnet\s*$", RegexOptions.Multiline)]
    private static partial Regex ComposeDotnetBuilds();

    [GeneratedRegex(@"^\s*APP_NAME:\s*(?<app>[a-z0-9-]+)\s*$", RegexOptions.Multiline)]
    private static partial Regex ComposeAppName();

    [GeneratedRegex(@"^\s*-\s*target:\s*(?<target>[a-z0-9-]+)\s*$", RegexOptions.Multiline)]
    private static partial Regex CiMatrixTarget();

    [GeneratedRegex(@"^\s*app_name:\s*(?<app>[a-z0-9-]+)\s*$", RegexOptions.Multiline)]
    private static partial Regex CiMatrixAppName();

    [GeneratedRegex(@"dependency-name:\s*""mcr\.microsoft\.com/dotnet/\*""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex DotnetMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""Microsoft\.AspNetCore\.\*""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetAspNetMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""Microsoft\.EntityFrameworkCore\*""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetEfCoreMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""dotnet-ef""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetDotnetEfMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""Npgsql\*""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetNpgsqlMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""xunit\*""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetXunitMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""Microsoft\.NET\.Test\.Sdk""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetTestSdkMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""TngTech\.ArchUnitNET\*""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetArchUnitMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""Microsoft\.CodeAnalysis\.\*""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetCodeAnalysisMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""SonarAnalyzer\.CSharp""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetSonarMajorIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""Anthropic\*""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major""\]")]
    private static partial Regex NugetAnthropicMajorIgnoreRule();

    private static IReadOnlyList<string> ValidateDependabotIgnoreUniqueness(string yamlContent) =>
        DependencyValidatorService.ValidateDependabotContent(yamlContent);


    [GeneratedRegex(@"dependency-name:\s*""SonarAnalyzer\.CSharp""\s*\r?\n\s*versions:\s*\[""\>= 10\.38\.0""\]")]
    private static partial Regex NugetSonarAnalyzerIgnoreRule();

    [GeneratedRegex(@"dependency-name:\s*""python""\s*\r?\n\s*update-types:\s*\[""version-update:semver-major"",\s*""version-update:semver-minor""\]")]
    private static partial Regex ScePythonIgnoreRule();

    [GeneratedRegex(@"dotnet-11-servicing:\s*\r?\n\s*patterns:(?:\s*\r?\n\s*-\s*""[^""]+"")*\s*\r?\n\s*-\s*""dotnet-ef""")]
    private static partial Regex DotnetServicingDotnetEfGroupRule();

    [GeneratedRegex(@"^\s*open-pull-requests-limit:\s*(?<limit>\d+)\s*$", RegexOptions.Multiline)]
    private static partial Regex OpenPullRequestsLimitLine();

    [GeneratedRegex(@"^\s*day:\s*""(?<day>[a-z]+)""\s*$", RegexOptions.Multiline)]
    private static partial Regex ScheduleDayLine();

    [GeneratedRegex(@"^\s*time:\s*""06:00""\s*\r?\n\s*timezone:\s*""UTC""\s*$", RegexOptions.Multiline)]
    private static partial Regex ScheduleTimeUtcBlock();

    [GeneratedRegex(@"^\s*cooldown:\s*\r?\n\s*default-days:\s*7\s*$", RegexOptions.Multiline)]
    private static partial Regex CooldownDefaultDaysBlock();

    [GeneratedRegex(@"dependency-name:\s*""r-base""\s*\r?\n\s*update-types:\s*\[\s*""version-update:semver-major"",\s*""version-update:semver-minor"",\s*""version-update:semver-patch"",?\s*\]")]
    private static partial Regex SceRIgnoreRule();
}
