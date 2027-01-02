using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Kernel.Time;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Unit tests for <see cref="DotNetSbomGeneratorService"/> covering <c>obj/project.assets.json</c> parsing,
/// direct and transitive NuGet components, dependency edges, SHA-512 hash extraction, SPDX license resolution,
/// deterministic byte-identical output for a fixed <see cref="IClock"/>, and fail-closed behavior.
/// </summary>
public sealed class DotNetSbomGeneratorServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dotnet-sbom-test-{Guid.NewGuid():N}");

    public DotNetSbomGeneratorServiceTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }

    private void Write(string relativePath, string content)
    {
        string full = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private string CreateNugetCachePackage(string id, string version, string nuspecBody, string? embeddedFile = null, string? embeddedContent = null)
    {
        string cacheRoot = Path.Combine(_root, ".nuget-cache");
        string pkgDir = Path.Combine(cacheRoot, id.ToLowerInvariant(), version.ToLowerInvariant());
        Directory.CreateDirectory(pkgDir);
        File.WriteAllText(Path.Combine(pkgDir, $"{id.ToLowerInvariant()}.nuspec"), nuspecBody);
        if (embeddedFile is not null && embeddedContent is not null)
        {
            File.WriteAllText(Path.Combine(pkgDir, embeddedFile), embeddedContent);
        }

        return cacheRoot;
    }

    [Fact]
    public void Generate_EmitsCompleteDeterministicCycloneDx16SbomWithHashesLicensesAndEdges()
    {
        byte[] npgsqlDigest = SHA512.HashData(Encoding.UTF8.GetBytes("npgsql-package-payload"));
        string npgsqlSha512Base64 = Convert.ToBase64String(npgsqlDigest);
        string npgsqlSha512Hex = Convert.ToHexStringLower(npgsqlDigest);

        byte[] transitiveDigest = SHA512.HashData(Encoding.UTF8.GetBytes("transitive-package-payload"));
        string transitiveSha512Base64 = Convert.ToBase64String(transitiveDigest);
        string transitiveSha512Hex = Convert.ToHexStringLower(transitiveDigest);

        string cacheRoot = CreateNugetCachePackage(
            "Npgsql",
            "11.0.0",
            """
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>Npgsql</id>
                <version>11.0.0</version>
                <license type="expression">PostgreSQL</license>
              </metadata>
            </package>
            """);

        CreateNugetCachePackage(
            "Microsoft.Extensions.Logging.Abstractions",
            "11.0.1",
            """
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>Microsoft.Extensions.Logging.Abstractions</id>
                <version>11.0.1</version>
                <license type="file">LICENSE.TXT</license>
              </metadata>
            </package>
            """,
            "LICENSE.TXT",
            "Permission is hereby granted, free of charge, to any person obtaining a copy. THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND.");

        string escapedCache = cacheRoot.Replace("\\", "\\\\");
        Write("apps/host/obj/project.assets.json", $$"""
            {
              "version": 3,
              "targets": {
                "net11.0": {
                  "Npgsql/11.0.0": {
                    "type": "package",
                    "dependencies": {
                      "Microsoft.Extensions.Logging.Abstractions": "10.0.0"
                    }
                  },
                  "Microsoft.Extensions.Logging.Abstractions/11.0.1": {
                    "type": "package"
                  }
                }
              },
              "libraries": {
                "Npgsql/11.0.0": {
                  "sha512": "{{npgsqlSha512Base64}}",
                  "type": "package",
                  "path": "npgsql/11.0.0"
                },
                "Microsoft.Extensions.Logging.Abstractions/11.0.1": {
                  "sha512": "{{transitiveSha512Base64}}",
                  "type": "package",
                  "path": "microsoft.extensions.logging.abstractions/11.0.1"
                }
              },
              "projectFileDependencyGroups": {
                "net11.0": [
                  "Npgsql >= 11.0.0"
                ]
              },
              "packageFolders": {
                "{{escapedCache}}": {}
              },
              "project": {
                "frameworks": {
                  "net11.0": {
                    "dependencies": {
                      "Npgsql": {
                        "target": "Package",
                        "version": "[11.0.0, )"
                      }
                    }
                  }
                }
              }
            }
            """);

        // Second project referencing the same package in different ID casing to verify deduplication.
        Write("apps/worker/obj/project.assets.json", $$"""
            {
              "version": 3,
              "targets": {
                "net11.0": {
                  "npgsql/11.0.0": {
                    "type": "package",
                    "dependencies": {
                      "Microsoft.Extensions.Logging.Abstractions": "11.0.1"
                    }
                  },
                  "Microsoft.Extensions.Logging.Abstractions/11.0.1": {
                    "type": "package"
                  }
                }
              },
              "libraries": {
                "npgsql/11.0.0": {
                  "sha512": "{{npgsqlSha512Base64}}",
                  "type": "package",
                  "path": "npgsql/11.0.0"
                },
                "Microsoft.Extensions.Logging.Abstractions/11.0.1": {
                  "sha512": "{{transitiveSha512Base64}}",
                  "type": "package",
                  "path": "microsoft.extensions.logging.abstractions/11.0.1"
                }
              },
              "packageFolders": {
                "{{escapedCache}}": {}
              }
            }
            """);

        var clock = new FixedClock(new DateTimeOffset(2027, 1, 2, 12, 30, 0, TimeSpan.Zero));
        string output1 = Path.Combine(_root, "out", "sbom-1.cdx.json");
        string output2 = Path.Combine(_root, "out", "sbom-2.cdx.json");

        var result1 = DotNetSbomGeneratorService.Generate(_root, output1, "2.4.0", clock);
        var result2 = DotNetSbomGeneratorService.Generate(_root, output2, "2.4.0", clock);

        result1.Succeeded.Should().BeTrue();
        result2.Succeeded.Should().BeTrue();
        result1.ComponentCount.Should().Be(2);
        result1.DirectDependencyCount.Should().Be(1);
        result1.DependencyEdgeCount.Should().Be(2);

        byte[] bytes1 = File.ReadAllBytes(output1);
        byte[] bytes2 = File.ReadAllBytes(output2);
        bytes1.Should().Equal(bytes2, "identical restore inputs and IClock timestamp must produce byte-identical SBOM output");

        using var doc = JsonDocument.Parse(bytes1);
        JsonElement root = doc.RootElement;
        root.GetProperty("bomFormat").GetString().Should().Be("CycloneDX");
        root.GetProperty("specVersion").GetString().Should().Be("1.6");
        root.GetProperty("version").GetInt32().Should().Be(1);
        root.GetProperty("serialNumber").GetString().Should().StartWith("urn:uuid:");

        JsonElement metadata = root.GetProperty("metadata");
        metadata.GetProperty("timestamp").GetString().Should().Be("2027-01-02T12:30:00Z");
        metadata.GetProperty("component").GetProperty("name").GetString().Should().Be("Cadence.slnx");
        metadata.GetProperty("component").GetProperty("version").GetString().Should().Be("2.4.0");
        metadata.GetProperty("tools").GetProperty("components")[0].GetProperty("name").GetString().Should().Be("Cadence.Cli");

        var components = root.GetProperty("components").EnumerateArray().ToList();
        components.Should().HaveCount(2);

        // Deterministic OrdinalIgnoreCase sort: Microsoft.Extensions.Logging.Abstractions before Npgsql.
        components[0].GetProperty("name").GetString().Should().Be("Microsoft.Extensions.Logging.Abstractions");
        components[0].GetProperty("purl").GetString().Should().Be("pkg:nuget/Microsoft.Extensions.Logging.Abstractions@11.0.1");
        components[0].GetProperty("hashes")[0].GetProperty("alg").GetString().Should().Be("SHA-512");
        components[0].GetProperty("hashes")[0].GetProperty("content").GetString().Should().Be(transitiveSha512Hex);
        components[0].GetProperty("licenses")[0].GetProperty("expression").GetString().Should().Be("MIT");

        components[1].GetProperty("name").GetString().Should().Be("Npgsql");
        components[1].GetProperty("purl").GetString().Should().Be("pkg:nuget/Npgsql@11.0.0");
        components[1].GetProperty("hashes")[0].GetProperty("content").GetString().Should().Be(npgsqlSha512Hex);
        components[1].GetProperty("licenses")[0].GetProperty("expression").GetString().Should().Be("PostgreSQL");

        var dependencies = root.GetProperty("dependencies").EnumerateArray().ToList();
        dependencies.Should().HaveCount(3);
        dependencies[0].GetProperty("ref").GetString().Should().Be("cadence-slnx");
        dependencies[0].GetProperty("dependsOn").EnumerateArray().Select(e => e.GetString())
            .Should().Equal("pkg:nuget/Npgsql@11.0.0");

        var npgsqlDep = dependencies.Single(d => d.GetProperty("ref").GetString() == "pkg:nuget/Npgsql@11.0.0");
        npgsqlDep.GetProperty("dependsOn").EnumerateArray().Select(e => e.GetString())
            .Should().Equal("pkg:nuget/Microsoft.Extensions.Logging.Abstractions@11.0.1");
    }

    [Fact]
    public void Generate_FailsClosedWhenNoProjectAssetsFilesExist()
    {
        string outputPath = Path.Combine(_root, "sbom.cdx.json");
        var clock = new FixedClock(new DateTimeOffset(2027, 1, 2, 12, 30, 0, TimeSpan.Zero));

        var result = DotNetSbomGeneratorService.Generate(_root, outputPath, clock: clock);

        result.Succeeded.Should().BeFalse();
        result.Errors.Should().ContainSingle(e => e.Contains("dotnet restore Cadence.slnx", StringComparison.Ordinal));
        File.Exists(outputPath).Should().BeFalse();
    }

    [Fact]
    public void Generate_FailsClosedWhenProjectAssetsJsonIsMalformed()
    {
        Write("apps/broken/obj/project.assets.json", "{ not-valid-json");
        string outputPath = Path.Combine(_root, "sbom.cdx.json");
        var clock = new FixedClock(new DateTimeOffset(2027, 1, 2, 12, 30, 0, TimeSpan.Zero));

        var result = DotNetSbomGeneratorService.Generate(_root, outputPath, clock: clock);

        result.Succeeded.Should().BeFalse();
        result.Errors.Should().ContainSingle(e => e.Contains("apps/broken/obj/project.assets.json", StringComparison.Ordinal));
        File.Exists(outputPath).Should().BeFalse();
    }

    [Fact]
    public void Generate_MarksTestOnlyPackagesExcludedAndOmitsThemFromRootDependsOn()
    {
        string cacheRoot = CreateNugetCachePackage(
            "Npgsql",
            "11.0.0",
            """
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>Npgsql</id>
                <version>11.0.0</version>
                <license type="expression">PostgreSQL</license>
              </metadata>
            </package>
            """);

        CreateNugetCachePackage(
            "xunit",
            "2.9.3",
            """
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>xunit</id>
                <version>2.9.3</version>
                <license type="expression">Apache-2.0</license>
              </metadata>
            </package>
            """);

        string escapedCache = cacheRoot.Replace("\\", "\\\\");
        Write("apps/host/obj/project.assets.json", $$"""
            {
              "version": 3,
              "targets": {
                "net11.0": {
                  "Npgsql/11.0.0": { "type": "package" }
                }
              },
              "libraries": {
                "Npgsql/11.0.0": {
                  "type": "package",
                  "path": "npgsql/11.0.0"
                }
              },
              "projectFileDependencyGroups": {
                "net11.0": [ "Npgsql >= 11.0.0" ]
              },
              "packageFolders": { "{{escapedCache}}": {} }
            }
            """);

        Write("tests/host/obj/project.assets.json", $$"""
            {
              "version": 3,
              "targets": {
                "net11.0": {
                  "xunit/2.9.3": { "type": "package" }
                }
              },
              "libraries": {
                "xunit/2.9.3": {
                  "type": "package",
                  "path": "xunit/2.9.3"
                }
              },
              "projectFileDependencyGroups": {
                "net11.0": [ "xunit >= 2.9.3" ]
              },
              "packageFolders": { "{{escapedCache}}": {} }
            }
            """);

        Write("packages/testing/src/obj/project.assets.json", $$"""
            {
              "version": 3,
              "targets": {
                "net11.0": {
                  "Microsoft.AspNetCore.Mvc.Testing/11.0.0": { "type": "package" }
                }
              },
              "libraries": {
                "Microsoft.AspNetCore.Mvc.Testing/11.0.0": {
                  "type": "package",
                  "path": "microsoft.aspnetcore.mvc.testing/11.0.0"
                }
              },
              "projectFileDependencyGroups": {
                "net11.0": [ "Microsoft.AspNetCore.Mvc.Testing >= 11.0.0" ]
              },
              "packageFolders": { "{{escapedCache}}": {} }
            }
            """);

        Write("custom/harness/Custom.Harness.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <IsTestProject>true</IsTestProject>
              </PropertyGroup>
            </Project>
            """);

        Write("custom/harness/obj/project.assets.json", $$"""
            {
              "version": 3,
              "targets": {
                "net11.0": {
                  "Moq/4.20.0": { "type": "package" }
                }
              },
              "libraries": {
                "Moq/4.20.0": {
                  "type": "package",
                  "path": "moq/4.20.0"
                }
              },
              "projectFileDependencyGroups": {
                "net11.0": [ "Moq >= 4.20.0" ]
              },
              "packageFolders": { "{{escapedCache}}": {} }
            }
            """);

        string outputPath = Path.Combine(_root, "out", "sbom-scope.cdx.json");
        var clock = new FixedClock(new DateTimeOffset(2027, 1, 2, 12, 30, 0, TimeSpan.Zero));

        var result = DotNetSbomGeneratorService.Generate(_root, outputPath, "2.4.0", clock);

        result.Succeeded.Should().BeTrue();
        result.ComponentCount.Should().Be(4);
        result.DirectDependencyCount.Should().Be(1);

        using var doc = JsonDocument.Parse(File.ReadAllText(outputPath));
        JsonElement root = doc.RootElement;
        var components = root.GetProperty("components").EnumerateArray().ToList();

        var npgsql = components.Single(c => c.GetProperty("name").GetString() == "Npgsql");
        npgsql.TryGetProperty("scope", out _).Should().BeFalse("shipped product packages use implicit CycloneDX required scope");

        var xunit = components.Single(c => c.GetProperty("name").GetString() == "xunit");
        xunit.GetProperty("scope").GetString().Should().Be("excluded", "test-only packages must be marked scope=excluded");

        var mvcTesting = components.Single(c => c.GetProperty("name").GetString() == "Microsoft.AspNetCore.Mvc.Testing");
        mvcTesting.GetProperty("scope").GetString().Should().Be("excluded", "packages/testing/ packages must be marked scope=excluded");

        var moq = components.Single(c => c.GetProperty("name").GetString() == "Moq");
        moq.GetProperty("scope").GetString().Should().Be("excluded", "IsTestProject=true project packages must be marked scope=excluded");

        var rootDeps = root.GetProperty("dependencies")
            .EnumerateArray()
            .Single(d => d.GetProperty("ref").GetString() == "cadence-slnx")
            .GetProperty("dependsOn")
            .EnumerateArray()
            .Select(e => e.GetString())
            .ToList();

        rootDeps.Should().Equal("pkg:nuget/Npgsql@11.0.0");
    }

    [Fact]
    public void Generate_ProducesIdenticalSerialNumberAcrossDifferentClocks_AndHonorsSourceDateEpoch()
    {
        Write("apps/host/obj/project.assets.json", """
            {
              "version": 3,
              "targets": {
                "net11.0": {
                  "Npgsql/11.0.0": { "type": "package" }
                }
              },
              "libraries": {
                "Npgsql/11.0.0": {
                  "type": "package",
                  "path": "npgsql/11.0.0"
                }
              },
              "projectFileDependencyGroups": {
                "net11.0": [ "Npgsql >= 11.0.0" ]
              }
            }
            """);

        string output1 = Path.Combine(_root, "out", "sbom-clock1.cdx.json");
        string output2 = Path.Combine(_root, "out", "sbom-clock2.cdx.json");

        var clock1 = new FixedClock(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
        var clock2 = new FixedClock(new DateTimeOffset(2027, 1, 3, 18, 45, 30, TimeSpan.Zero));

        var result1 = DotNetSbomGeneratorService.Generate(_root, output1, "2.4.0", clock1);
        var result2 = DotNetSbomGeneratorService.Generate(_root, output2, "2.4.0", clock2);

        result1.Succeeded.Should().BeTrue();
        result2.Succeeded.Should().BeTrue();

        using var doc1 = JsonDocument.Parse(File.ReadAllText(output1));
        using var doc2 = JsonDocument.Parse(File.ReadAllText(output2));

        doc1.RootElement.GetProperty("serialNumber").GetString()
            .Should().Be(doc2.RootElement.GetProperty("serialNumber").GetString(),
                "serialNumber must be derived from BOM content only, independent of wall-clock timestamp");
        doc1.RootElement.GetProperty("metadata").GetProperty("timestamp").GetString().Should().Be("2027-01-02T12:00:00Z");
        doc2.RootElement.GetProperty("metadata").GetProperty("timestamp").GetString().Should().Be("2027-01-03T18:45:30Z");

        DateTimeOffset resolvedEpoch = DotNetSbomGeneratorService.ResolveTimestamp(clock: null, sourceDateEpochOverride: "1798893000");
        resolvedEpoch.Should().Be(DateTimeOffset.FromUnixTimeSeconds(1798893000));
    }

    [Fact]
    public void Generate_RealRepositoryRestoreGraph_PassesVerifySbomBundleGate()
    {
        string repoRoot = FindRepoRoot();
        string sbomDir = Path.Combine(_root, "real-repo-sboms");
        Directory.CreateDirectory(sbomDir);

        string dotnetSbomPath = Path.Combine(sbomDir, "sbom-source-dotnet.cdx.json");
        var clock = new FixedClock(new DateTimeOffset(2027, 1, 2, 12, 30, 0, TimeSpan.Zero));

        var result = DotNetSbomGeneratorService.Generate(repoRoot, dotnetSbomPath, "0.0.0-pr-ci", clock);

        result.Succeeded.Should().BeTrue(
            $"generating the .NET SBOM on the real restored repository must succeed: {string.Join("; ", result.Errors)}");
        result.ComponentCount.Should().BeGreaterThan(0);
        result.DirectDependencyCount.Should().BeGreaterThan(0);
        result.DependencyEdgeCount.Should().BeGreaterThan(result.DirectDependencyCount);

        using var doc = JsonDocument.Parse(File.ReadAllText(dotnetSbomPath));
        var components = doc.RootElement.GetProperty("components").EnumerateArray().ToList();
        var rootDependsOn = doc.RootElement.GetProperty("dependencies")
            .EnumerateArray()
            .Single(d => d.GetProperty("ref").GetString() == "cadence-slnx")
            .GetProperty("dependsOn")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        string[] requiredCohortPackages =
        [
            "Npgsql",
            "Microsoft.EntityFrameworkCore",
            "MassTransit",
            "Microsoft.AspNetCore.Authentication.JwtBearer",
            "OpenTelemetry.Extensions.Hosting",
            "System.Security.Cryptography.Pkcs",
        ];

        foreach (string cohortPkg in requiredCohortPackages)
        {
            var matched = components.FirstOrDefault(c =>
                string.Equals(c.GetProperty("name").GetString(), cohortPkg, StringComparison.OrdinalIgnoreCase));
            matched.ValueKind.Should().Be(JsonValueKind.Object, $"cohort package '{cohortPkg}' must be present in the real .NET SBOM");
            matched.TryGetProperty("scope", out _).Should().BeFalse($"shipped cohort package '{cohortPkg}' must not be marked scope=excluded");
        }

        var xunitComponent = components.FirstOrDefault(c =>
            string.Equals(c.GetProperty("name").GetString(), "xunit", StringComparison.OrdinalIgnoreCase));
        if (xunitComponent.ValueKind == JsonValueKind.Object)
        {
            xunitComponent.GetProperty("scope").GetString().Should().Be("excluded", "test-only package xunit must be marked scope=excluded");
            rootDependsOn.Should().NotContain(xunitComponent.GetProperty("bom-ref").GetString()!);
        }

        var mvcTestingComponent = components.FirstOrDefault(c =>
            string.Equals(c.GetProperty("name").GetString(), "Microsoft.AspNetCore.Mvc.Testing", StringComparison.OrdinalIgnoreCase));
        mvcTestingComponent.ValueKind.Should().Be(
            JsonValueKind.Object,
            "Microsoft.AspNetCore.Mvc.Testing from packages/testing/src/Cadence.Testing.csproj must be present in the real restore graph");
        mvcTestingComponent.GetProperty("scope").GetString().Should().Be(
            "excluded",
            "test-helper package Microsoft.AspNetCore.Mvc.Testing must be marked scope=excluded");
        rootDependsOn.Should().NotContain(mvcTestingComponent.GetProperty("bom-ref").GetString()!);

        // Pair the real .NET SBOM with a minimal valid pnpm SBOM fixture to exercise verify-release-envelope.mjs --verify-sboms
        // against the real Directory.Packages.props and restored .NET graph in PR CI.
        string pnpmSbomPath = Path.Combine(sbomDir, "sbom-source-pnpm.cdx.json");
        File.WriteAllText(pnpmSbomPath, """
            {
              "bomFormat": "CycloneDX",
              "specVersion": "1.6",
              "version": 1,
              "components": [
                {
                  "type": "library",
                  "bom-ref": "pkg:npm/vue@3.5.0",
                  "name": "vue",
                  "version": "3.5.0",
                  "purl": "pkg:npm/vue@3.5.0"
                }
              ]
            }
            """);

        var startInfo = new ProcessStartInfo("node")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(Path.Combine(repoRoot, "scripts", "verify-release-envelope.mjs"));
        startInfo.ArgumentList.Add("--verify-sboms");
        startInfo.ArgumentList.Add(sbomDir);
        startInfo.ArgumentList.Add("--packages-props");
        startInfo.ArgumentList.Add(Path.Combine(repoRoot, "Directory.Packages.props"));

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to launch node for verify-release-envelope.mjs --verify-sboms.");
        string stdOut = process.StandardOutput.ReadToEnd();
        string stdErr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        process.ExitCode.Should().Be(0, $"verify-release-envelope.mjs --verify-sboms must pass on the real restored graph.\nSTDOUT:\n{stdOut}\nSTDERR:\n{stdErr}");
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "Cadence.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate Cadence.slnx from test base directory.");
    }
}
