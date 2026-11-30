using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using Cadence.ToolingCore.OpenApi;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Testing;

/// <summary>
/// Verifies static NuGet pin reachability, comment-safe <c>.csproj</c> and <c>package.json</c> consumer scanning,
/// <c>pnpm-lock.yaml</c> catalog peer-split enforcement, and multi-version lockfile ratcheting in
/// <see cref="DependencyValidatorService"/>.
/// </summary>
public sealed class DependencyUsageAndLockfileSentinelTests : IDisposable
{
    private static readonly string Root = OpenApiToolingService.FindRepoRoot();
    private readonly string _tempDir = Directory.CreateTempSubdirectory("cadence-dep-usage-").FullName;

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    [Fact]
    public void LiveRepository_PassesDependencySentinel_WithZeroTypescript702Splits_AndCleanCentralPins()
    {
        DependencyValidatorService.ValidateDependencies(Root).Should().Be(0);

        string lockfile = File.ReadAllText(Path.Combine(Root, "pnpm-lock.yaml"));
        lockfile.Should().NotContain("typescript@7.0.2",
            "apps/subject-portal must pin typescript via catalog: so pnpm-lock.yaml resolves zero typescript@7.0.2 peer splits");

        var packagesDoc = XDocument.Load(Path.Combine(Root, "Directory.Packages.props"));
        var pinnedIds = packagesDoc.Descendants("PackageVersion")
            .Select(e => e.Attribute("Include")?.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        pinnedIds.Should().NotContain("OpenTelemetry.Exporter.Prometheus.AspNetCore");
        pinnedIds.Should().NotContain("nClam");
        pinnedIds.Should().Contain([
            "Microsoft.Extensions.Options",
            "Microsoft.Extensions.Options.ConfigurationExtensions",
            "Microsoft.IdentityModel.Protocols.OpenIdConnect",
            "SSH.NET",
            "Microsoft.Extensions.AI.Abstractions",
        ]);
    }

    [Fact]
    public void ValidateDependencies_RejectsDeadDirectoryPackagesPropsPin_AndOrphanedTransitivePin()
    {
        SeedCleanDotNetFixture(_tempDir);
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(0);

        // 1. Dead central pin (for example nClam or unreferenced OpenTelemetry.Exporter.Prometheus.AspNetCore) must fail closed.
        string cleanPackagesProps = File.ReadAllText(Path.Combine(_tempDir, "Directory.Packages.props"));
        Write(
            "Directory.Packages.props",
            cleanPackagesProps.Replace(
                "</ItemGroup>",
                "  <PackageVersion Include=\"nClam\" Version=\"9.0.0\" />\n  </ItemGroup>",
                StringComparison.Ordinal));
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(1,
            "zero-consumer <PackageVersion> pins in Directory.Packages.props must fail closed");

        Write(
            "Directory.Packages.props",
            cleanPackagesProps.Replace(
                "</ItemGroup>",
                "  <PackageVersion Include=\"OpenTelemetry.Exporter.Prometheus.AspNetCore\" Version=\"1.11.2-beta.1\" />\n  </ItemGroup>",
                StringComparison.Ordinal));
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(1,
            "the former OpenTelemetry.Exporter.Prometheus.AspNetCore cohort exemption must be removed");

        // 2. Restore clean Directory.Packages.props, then orphan preserved transitive pin SSH.NET by removing Testcontainers.PostgreSql.
        Write("Directory.Packages.props", cleanPackagesProps);
        Write(
            "apps/sample/Sample.csproj",
            File.ReadAllText(Path.Combine(_tempDir, "apps/sample/Sample.csproj"))
                .Replace("<PackageReference Include=\"Testcontainers.PostgreSql\" />", string.Empty, StringComparison.Ordinal));
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(1,
            "preserved transitive cohort pins with zero active parent <PackageReference> consumers must fail closed");
    }

    [Fact]
    public void ValidateDependencies_StripsCSharpComments_AndClassifiesOpenApiAndBuildPackages()
    {
        SeedCleanDotNetFixture(_tempDir);

        // Comment-only mentions of CsvHelper must NOT count as usage, while string literals in unrelated code don't mask comment stripping.
        string cleanCs = File.ReadAllText(Path.Combine(_tempDir, "apps/sample/Program.cs"));
        Write(
            "apps/sample/Program.cs",
            cleanCs.Replace(
                "using CsvHelper;",
                "// using CsvHelper;\n/* CsvReader and CsvWriter mentioned only in comments */",
                StringComparison.Ordinal));
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(1,
            "comment-only C# mentions must be stripped before matching NuGet package consumers");

        // Restore CsvHelper usage, then remove MapGet so Microsoft.AspNetCore.OpenApi has neither OpenAPI calls nor Minimal API route verbs.
        Write(
            "apps/sample/Program.cs",
            cleanCs.Replace("app.MapGet(\"/ping\", () => \"ok\");", "app.MapHealthChecks(\"/health\");", StringComparison.Ordinal));
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(1,
            "non-endpoint scaffold hosts without OpenAPI calls or Minimal API route verbs must not retain Microsoft.AspNetCore.OpenApi");
    }

    [Fact]
    public void ValidateDependencies_RejectsUnusedNpmPackages_IgnoringJsAndVueComments()
    {
        Write(
            "pnpm-workspace.yaml",
            """
            packages:
              - "apps/*"
            catalog:
              vite: ^8.3.8
              concurrently: ^9.1.2
            """);
        Write(
            "package.json",
            """
            {
              "name": "fixture-root",
              "private": true,
              "devDependencies": {
                "vite": "catalog:",
                "concurrently": "catalog:"
              }
            }
            """);
        Write(
            "src/build.mjs",
            """
            import { build } from "vite";
            // import "concurrently";
            /* "concurrently" inside block comment */
            export const run = () => build({ logLevel: "silent" });
            """);

        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(1,
            "unused npm packages mentioned only inside JS comments must fail closed");

        Write(
            "package.json",
            """
            {
              "name": "fixture-root",
              "private": true,
              "devDependencies": {
                "vite": "catalog:"
              }
            }
            """);
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(0);
    }

    [Fact]
    public void ValidateDependencies_RejectsCatalogPeerSplits_AndUnratchetedMultiVersionLockfileGrowth()
    {
        Write(
            "pnpm-workspace.yaml",
            """
            packages:
              - "apps/*"
            catalog:
              typescript: ^6.0.3
              vue-tsc: ^3.2.6
            """);
        Write(
            "package.json",
            """
            {
              "name": "fixture-root",
              "private": true,
              "scripts": {
                "typecheck": "vue-tsc --noEmit"
              },
              "devDependencies": {
                "typescript": "catalog:",
                "vue-tsc": "catalog:"
              }
            }
            """);
        Write("src/app.ts", "export const version: number = 1;\n");

        const string cleanLockfile = """
            lockfileVersion: '9.0'

            catalogs:
              default:
                typescript:
                  specifier: ^6.0.3
                  version: 6.0.3
                vue-tsc:
                  specifier: ^3.2.6
                  version: 3.2.6

            importers:
              .:
                devDependencies:
                  typescript:
                    specifier: catalog:
                    version: 6.0.3
                  vue-tsc:
                    specifier: catalog:
                    version: 3.2.6(typescript@6.0.3)

            packages:
              typescript@6.0.3:
                resolution: {integrity: sha512-stub}
              vue-tsc@3.2.6:
                resolution: {integrity: sha512-stub}

            snapshots:
              typescript@6.0.3: {}
              vue-tsc@3.2.6(typescript@6.0.3):
                dependencies:
                  typescript: 6.0.3
            """;

        Write("pnpm-lock.yaml", cleanLockfile);
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(0);

        // 1. Peer split against default catalog (for example vue-tsc resolving typescript@7.0.2) must fail closed.
        Write(
            "pnpm-lock.yaml",
            cleanLockfile.Replace("vue-tsc@3.2.6(typescript@6.0.3):", "vue-tsc@3.2.6(typescript@7.0.2):", StringComparison.Ordinal));
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(1,
            "catalog peer version splits in pnpm-lock.yaml snapshots must fail closed");

        // 2. Unbaselined multi-version package family must fail closed even when no baseline file exists yet.
        string multiVersionLockfile = cleanLockfile.Replace(
            "  vue-tsc@3.2.6:\n    resolution: {integrity: sha512-stub}",
            "  semver@7.6.3:\n    resolution: {integrity: sha512-a}\n  semver@7.7.4:\n    resolution: {integrity: sha512-b}\n  vue-tsc@3.2.6:\n    resolution: {integrity: sha512-stub}",
            StringComparison.Ordinal);
        Write("pnpm-lock.yaml", multiVersionLockfile);
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(1,
            "unbaselined multi-version package families in pnpm-lock.yaml must fail closed");

        // 3. Baselining 'semver' admits the pre-existing split, and resolving 'semver' requires shrinking the baseline.
        Write("baselines/dependencies/pnpm-lock-multi-version.baseline.txt", "# baseline\nsemver\n");
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(0);

        Write("pnpm-lock.yaml", cleanLockfile);
        DependencyValidatorService.ValidateDependencies(_tempDir).Should().Be(1,
            "resolved multi-version families retained in pnpm-lock-multi-version.baseline.txt must fail closed until pruned");
    }

    private static void SeedCleanDotNetFixture(string root)
    {
        string buildProps = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));
        WriteAt(root, "Directory.Build.props", buildProps);

        WriteAt(
            root,
            "Directory.Packages.props",
            """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                <CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="$(DotNetServicingVersion)" />
                <PackageVersion Include="Microsoft.AspNetCore.OpenApi" Version="$(DotNetServicingVersion)" />
                <PackageVersion Include="Microsoft.CodeAnalysis.NetAnalyzers" Version="10.0.202" />
                <PackageVersion Include="Microsoft.CodeAnalysis.BannedApiAnalyzers" Version="3.11.0-beta1.26073.2" />
                <PackageVersion Include="Microsoft.Extensions.AI" Version="$(DotNetAiVersion)" />
                <PackageVersion Include="Microsoft.Extensions.AI.Abstractions" Version="$(DotNetAiVersion)" />
                <PackageVersion Include="Microsoft.Extensions.Options" Version="$(DotNetServicingVersion)" />
                <PackageVersion Include="Microsoft.Extensions.Options.ConfigurationExtensions" Version="$(DotNetServicingVersion)" />
                <PackageVersion Include="Microsoft.IdentityModel.Protocols.OpenIdConnect" Version="$(IdentityModelVersion)" />
                <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="18.4.0" />
                <PackageVersion Include="OpenTelemetry.Extensions.Hosting" Version="$(OpenTelemetryVersion)" />
                <PackageVersion Include="SonarAnalyzer.CSharp" Version="10.6.0.109712" />
                <PackageVersion Include="SSH.NET" Version="2025.1.0" />
                <PackageVersion Include="Testcontainers.PostgreSql" Version="4.3.0" />
                <PackageVersion Include="CsvHelper" Version="33.1.0" />
              </ItemGroup>
            </Project>
            """);

        WriteAt(
            root,
            "apps/sample/Sample.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <ItemGroup>
                <PackageReference Include="CsvHelper" />
                <PackageReference Include="Microsoft.AspNetCore.Authentication.JwtBearer" />
                <PackageReference Include="Microsoft.AspNetCore.OpenApi" />
                <PackageReference Include="Microsoft.Extensions.AI" />
                <PackageReference Include="Microsoft.NET.Test.Sdk" />
                <PackageReference Include="OpenTelemetry.Extensions.Hosting" />
                <PackageReference Include="SonarAnalyzer.CSharp" />
                <PackageReference Include="Testcontainers.PostgreSql" />
              </ItemGroup>
            </Project>
            """);

        WriteAt(
            root,
            "apps/sample/Program.cs",
            """
            using CsvHelper;
            using Microsoft.AspNetCore.Authentication.JwtBearer;
            using Microsoft.Extensions.AI;
            using OpenTelemetry;
            using Testcontainers.PostgreSql;

            var app = WebApplication.CreateBuilder(args).Build();
            _ = JwtBearerDefaults.AuthenticationScheme;
            _ = typeof(IChatClient);
            _ = typeof(PostgreSqlBuilder);
            app.MapGet("/ping", () => "ok");
            """);
    }

    private void Write(string relativePath, string content) => WriteAt(_tempDir, relativePath, content);

    private static void WriteAt(string root, string relativePath, string content)
    {
        string fullPath = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }
}
