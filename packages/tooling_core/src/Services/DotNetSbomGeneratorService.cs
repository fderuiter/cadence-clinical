#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Cadence.Kernel.Time;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// Deterministic, Native AOT-safe CycloneDX 1.6 JSON source SBOM generator for restored .NET (<c>NuGet</c>) dependency
/// graphs. Consumes <see cref="DotNetRestoreGraphReader"/> so every component version, SHA-512 digest, dependency edge,
/// and SPDX license expression matches <see cref="LicenseComplianceService"/>.
/// </summary>
public static class DotNetSbomGeneratorService
{
    private const string RootBomRef = "cadence-slnx";
    private const string RootComponentName = "Cadence.slnx";
    private const string DefaultComponentVersion = "0.0.0-dev";
    private const string CliToolName = "Cadence.Cli";

    /// <summary>Structured summary of a CycloneDX 1.6 .NET SBOM generation run.</summary>
    public sealed record DotNetSbomGenerationResult(
        bool Succeeded,
        string OutputPath,
        int ComponentCount,
        int DirectDependencyCount,
        int DependencyEdgeCount,
        IReadOnlyList<string> Errors);

    /// <summary>
    /// Generates a deterministic CycloneDX 1.6 JSON SBOM from all restored <c>obj/project.assets.json</c> files under
    /// <paramref name="repoRoot"/> and writes it to <paramref name="outputPath"/>.
    /// </summary>
    /// <param name="repoRoot">Repository root containing restored .NET projects.</param>
    /// <param name="outputPath">Destination path for the CycloneDX 1.6 JSON document.</param>
    /// <param name="componentVersion">Optional root component version (e.g. SemVer tag); defaults to <c>0.0.0-dev</c>.</param>
    /// <param name="clock">Optional UTC clock for deterministic metadata timestamps (defaults to <see cref="SystemClock.Instance"/>).</param>
    public static DotNetSbomGenerationResult Generate(
        string repoRoot,
        string outputPath,
        string? componentVersion = null,
        IClock? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        string resolvedRoot = Path.GetFullPath(repoRoot);
        string resolvedOutput = Path.GetFullPath(outputPath);

        var graph = DotNetRestoreGraphReader.Read(resolvedRoot);
        if (graph.AssetsFiles.Count == 0)
        {
            return new DotNetSbomGenerationResult(
                Succeeded: false,
                OutputPath: resolvedOutput,
                ComponentCount: 0,
                DirectDependencyCount: 0,
                DependencyEdgeCount: 0,
                Errors:
                [
                    $"No obj/project.assets.json files found under '{resolvedRoot}'. Run 'dotnet restore Cadence.slnx' before generating the .NET CycloneDX SBOM.",
                ]);
        }

        if (graph.Errors.Count > 0)
        {
            var readErrors = graph.Errors
                .Select(err => $"Could not read '{err.RelativeAssetsPath}': {err.Message}. Run 'dotnet restore Cadence.slnx' and retry.")
                .ToArray();

            return new DotNetSbomGenerationResult(
                Succeeded: false,
                OutputPath: resolvedOutput,
                ComponentCount: 0,
                DirectDependencyCount: 0,
                DependencyEdgeCount: 0,
                Errors: readErrors);
        }

        if (graph.Packages.Count == 0)
        {
            return new DotNetSbomGenerationResult(
                Succeeded: false,
                OutputPath: resolvedOutput,
                ComponentCount: 0,
                DirectDependencyCount: 0,
                DependencyEdgeCount: 0,
                Errors:
                [
                    $"Restored obj/project.assets.json files under '{resolvedRoot}' resolved zero NuGet packages. Run 'dotnet restore Cadence.slnx' and retry.",
                ]);
        }

        string resolvedVersion = string.IsNullOrWhiteSpace(componentVersion)
            ? DefaultComponentVersion
            : componentVersion.Trim();
        string timestamp = ResolveTimestamp(clock).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        var sortedPackages = graph.Packages.Values
            .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Version, StringComparer.Ordinal)
            .ToList();

        var components = new List<CycloneDxComponent>(sortedPackages.Count);
        var bomRefByKey = new Dictionary<(string Id, string Version), string>(DotNetRestoreGraphReader.PackageKeyComparer);

        foreach (var pkg in sortedPackages)
        {
            string purl = BuildNugetPurl(pkg.Id, pkg.Version);
            var key = (pkg.Id, pkg.Version);
            bomRefByKey[key] = purl;

            List<CycloneDxHash>? hashes = TryNormalizeSha512Hex(pkg.Sha512, out string sha512Hex)
                ? [new CycloneDxHash("SHA-512", sha512Hex)]
                : null;

            string? spdx = DotNetRestoreGraphReader.ResolveNugetSpdxExpression(pkg.RelativePath, graph.PackageFolders, out _);
            List<CycloneDxLicenseChoice>? licenses = !string.IsNullOrWhiteSpace(spdx)
                ? [new CycloneDxLicenseChoice(spdx)]
                : null;

            string? scope = pkg.UsedInNonTestProject ? null : "excluded";

            components.Add(new CycloneDxComponent(
                Type: "library",
                BomRef: purl,
                Name: pkg.Id,
                Version: pkg.Version,
                Scope: scope,
                Purl: purl,
                Hashes: hashes,
                Licenses: licenses));
        }

        var directRefs = graph.NonTestDirectDependencies
            .Where(bomRefByKey.ContainsKey)
            .Select(k => bomRefByKey[k])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(r => r, StringComparer.Ordinal)
            .ToList();

        var dependencies = new List<CycloneDxDependency>(sortedPackages.Count + 1)
        {
            new(RootBomRef, directRefs),
        };

        int edgeCount = directRefs.Count;
        foreach (var pkg in sortedPackages)
        {
            var key = (pkg.Id, pkg.Version);
            string pkgRef = bomRefByKey[key];
            List<string> transitiveRefs = graph.PackageDependencies.TryGetValue(key, out var deps)
                ? deps
                    .Where(bomRefByKey.ContainsKey)
                    .Select(d => bomRefByKey[d])
                    .Where(r => !string.Equals(r, pkgRef, StringComparison.Ordinal))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(r => r, StringComparer.Ordinal)
                    .ToList()
                : [];

            edgeCount += transitiveRefs.Count;
            dependencies.Add(new CycloneDxDependency(pkgRef, transitiveRefs));
        }

        string cliVersion = ResolveCliVersion();
        string serialNumber = ComputeDeterministicSerialNumber(resolvedVersion, components, dependencies);

        var bom = new CycloneDxBom(
            BomFormat: "CycloneDX",
            SpecVersion: "1.6",
            SerialNumber: serialNumber,
            Version: 1,
            Metadata: new CycloneDxMetadata(
                Timestamp: timestamp,
                Tools: new CycloneDxTools(
                    Components:
                    [
                        new CycloneDxToolComponent("application", CliToolName, cliVersion),
                    ]),
                Component: new CycloneDxRootComponent(
                    Type: "application",
                    BomRef: RootBomRef,
                    Name: RootComponentName,
                    Version: resolvedVersion)),
            Components: components,
            Dependencies: dependencies);

        string json = JsonSerializer.Serialize(bom, CycloneDxJsonContext.Default.CycloneDxBom) + "\n";
        string? parentDir = Path.GetDirectoryName(resolvedOutput);
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        File.WriteAllText(resolvedOutput, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        return new DotNetSbomGenerationResult(
            Succeeded: true,
            OutputPath: resolvedOutput,
            ComponentCount: components.Count,
            DirectDependencyCount: directRefs.Count,
            DependencyEdgeCount: edgeCount,
            Errors: []);
    }

    private static string BuildNugetPurl(string packageId, string version) =>
        $"pkg:nuget/{packageId}@{version}";

    private static string ResolveCliVersion()
    {
        Version? version = typeof(DotNetSbomGeneratorService).Assembly.GetName().Version;
        return version is null ? "10.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    private static bool TryNormalizeSha512Hex(string? rawSha512, out string hexLower)
    {
        hexLower = string.Empty;
        if (string.IsNullOrWhiteSpace(rawSha512))
        {
            return false;
        }

        string trimmed = rawSha512.Trim();
        if (trimmed.Length == 128 && IsHexString(trimmed))
        {
            hexLower = trimmed.ToLowerInvariant();
            return true;
        }

        byte[] buffer = new byte[64];
        if (Convert.TryFromBase64String(trimmed, buffer, out int bytesWritten) && bytesWritten == 64)
        {
            hexLower = Convert.ToHexStringLower(buffer);
            return true;
        }

        return false;
    }

    private static bool IsHexString(string value)
    {
        foreach (char c in value)
        {
            if (!Uri.IsHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    internal static DateTimeOffset ResolveTimestamp(IClock? clock, string? sourceDateEpochOverride = null)
    {
        if (clock is not null)
        {
            return clock.UtcNow;
        }

        string? rawEpoch = sourceDateEpochOverride ?? Environment.GetEnvironmentVariable("SOURCE_DATE_EPOCH");
        if (!string.IsNullOrWhiteSpace(rawEpoch) &&
            long.TryParse(rawEpoch.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long epochSeconds) &&
            epochSeconds >= 0 &&
            epochSeconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return DateTimeOffset.FromUnixTimeSeconds(epochSeconds);
        }

        return SystemClock.Instance.UtcNow;
    }

    private static string ComputeDeterministicSerialNumber(
        string rootVersion,
        List<CycloneDxComponent> components,
        List<CycloneDxDependency> dependencies)
    {
        var sb = new StringBuilder();
        sb.Append(RootComponentName).Append('|').Append(rootVersion).Append('\n');
        foreach (var component in components)
        {
            sb.Append(component.BomRef)
                .Append('|')
                .Append(component.Scope ?? string.Empty)
                .Append('|')
                .Append(component.Hashes is { Count: > 0 } ? component.Hashes[0].Content : string.Empty)
                .Append('|')
                .Append(component.Licenses is { Count: > 0 } ? component.Licenses[0].Expression : string.Empty)
                .Append('\n');
        }

        foreach (var dep in dependencies)
        {
            sb.Append(dep.Ref).Append("->").AppendJoin(',', dep.DependsOn).Append('\n');
        }

        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        Span<byte> uuidBytes = stackalloc byte[16];
        digest.AsSpan(0, 16).CopyTo(uuidBytes);
        uuidBytes[6] = (byte)((uuidBytes[6] & 0x0F) | 0x50);
        uuidBytes[8] = (byte)((uuidBytes[8] & 0x3F) | 0x80);
        var guid = new Guid(uuidBytes, bigEndian: true);
        return $"urn:uuid:{guid:D}";
    }

    internal sealed record CycloneDxBom(
        [property: JsonPropertyName("bomFormat")] string BomFormat,
        [property: JsonPropertyName("specVersion")] string SpecVersion,
        [property: JsonPropertyName("serialNumber")] string SerialNumber,
        [property: JsonPropertyName("version")] int Version,
        [property: JsonPropertyName("metadata")] CycloneDxMetadata Metadata,
        [property: JsonPropertyName("components")] List<CycloneDxComponent> Components,
        [property: JsonPropertyName("dependencies")] List<CycloneDxDependency> Dependencies);

    internal sealed record CycloneDxMetadata(
        [property: JsonPropertyName("timestamp")] string Timestamp,
        [property: JsonPropertyName("tools")] CycloneDxTools Tools,
        [property: JsonPropertyName("component")] CycloneDxRootComponent Component);

    internal sealed record CycloneDxTools(
        [property: JsonPropertyName("components")] List<CycloneDxToolComponent> Components);

    internal sealed record CycloneDxToolComponent(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("version")] string Version);

    internal sealed record CycloneDxRootComponent(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("bom-ref")] string BomRef,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("version")] string Version);

    internal sealed record CycloneDxComponent(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("bom-ref")] string BomRef,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("scope")] string? Scope,
        [property: JsonPropertyName("purl")] string Purl,
        [property: JsonPropertyName("hashes")] List<CycloneDxHash>? Hashes,
        [property: JsonPropertyName("licenses")] List<CycloneDxLicenseChoice>? Licenses);

    internal sealed record CycloneDxHash(
        [property: JsonPropertyName("alg")] string Alg,
        [property: JsonPropertyName("content")] string Content);

    internal sealed record CycloneDxLicenseChoice(
        [property: JsonPropertyName("expression")] string Expression);

    internal sealed record CycloneDxDependency(
        [property: JsonPropertyName("ref")] string Ref,
        [property: JsonPropertyName("dependsOn")] List<string> DependsOn);
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DotNetSbomGeneratorService.CycloneDxBom))]
internal sealed partial class CycloneDxJsonContext : JsonSerializerContext;
