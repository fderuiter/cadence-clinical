using System;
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
}
