using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services;

/// <summary>
/// Maps changed repository files against <c>--base</c> (or <c>--all</c>) to the exact set of
/// local pre-PR checks run by <c>cadence preflight</c>.
/// </summary>
public static class PreflightPlanner
{
    public const string SolutionFile = "Cadence.sln";
    public const string ArchitectureTestsProject = "tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj";
    public const string FileSizeSentinelFilter = "FullyQualifiedName~PackageFileSizeSentinelTests";

    private static readonly HashSet<string> JsTsExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js", ".jsx", ".mjs", ".cjs", ".ts", ".tsx", ".mts", ".cts", ".vue",
    };

    private static readonly HashSet<string> GlobalMsBuildFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cadence.sln",
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Packages.props",
        "global.json",
        ".editorconfig",
    };

    /// <summary>Builds a deterministic <see cref="PreflightPlan"/> from the given options and changed files.</summary>
    public static PreflightPlan BuildPlan(
        PreflightOptions options,
        string effectiveBaseRef,
        IReadOnlyList<string> changedFiles,
        PreflightEnvironment environment)
    {
        if (options.All)
        {
            return new PreflightPlan(
                EffectiveBaseRef: effectiveBaseRef,
                IsFullScope: true,
                ChangedFiles: [],
                CSharpFormatFiles: [],
                RunWhitespaceFormat: true,
                ReleaseBuildTargets: [SolutionFile],
                RunFileSizeSentinel: true,
                RunSecurityAndDeid: true,
                RunFrontendChecks: true,
                FrontendPrettierFiles: [],
                FrontendEslintFiles: [],
                FrontendTypecheckFiles: [],
                RunOpenApi: true,
                RunApiClients: true);
        }

        var normalized = changedFiles
            .Select(NormalizePath)
            .Where(path => !string.IsNullOrEmpty(path) && environment.FileExists(path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        var csharpFiles = normalized
            .Where(static f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToList();

        bool hasGlobalMsBuild = normalized.Any(IsGlobalMsBuildFile);
        var releaseBuildTargets = ResolveReleaseBuildTargets(normalized, hasGlobalMsBuild, environment);

        bool hasJsTsFiles = normalized.Any(IsJsTsFile);
        var prettierFiles = hasJsTsFiles
            ? normalized.Where(f => FrontendQualityGateService.SupportedPrettierExtensions.Contains(Path.GetExtension(f))).ToList()
            : [];
        var eslintFiles = hasJsTsFiles
            ? normalized.Where(f => FrontendQualityGateService.SupportedEslintExtensions.Contains(Path.GetExtension(f))).ToList()
            : [];
        var typecheckFiles = hasJsTsFiles
            ? normalized.Where(f => FrontendQualityGateService.SupportedTypecheckExtensions.Contains(Path.GetExtension(f))).ToList()
            : [];

        bool hasOpenApiDocChange = normalized.Any(IsOpenApiArtifactPath);
        bool hasBackendOpenApiChange = (csharpFiles.Count > 0 || hasGlobalMsBuild || normalized.Any(IsCsprojFile))
            && environment.AffectsBackendOpenApi(normalized);
        bool runOpenApi = hasOpenApiDocChange || hasBackendOpenApiChange;

        bool runApiClients = runOpenApi || normalized.Any(environment.AffectsApiClients);

        return new PreflightPlan(
            EffectiveBaseRef: effectiveBaseRef,
            IsFullScope: false,
            ChangedFiles: normalized,
            CSharpFormatFiles: csharpFiles,
            RunWhitespaceFormat: csharpFiles.Count > 0 || hasGlobalMsBuild,
            ReleaseBuildTargets: releaseBuildTargets,
            RunFileSizeSentinel: true,
            RunSecurityAndDeid: true,
            RunFrontendChecks: hasJsTsFiles,
            FrontendPrettierFiles: prettierFiles,
            FrontendEslintFiles: eslintFiles,
            FrontendTypecheckFiles: typecheckFiles,
            RunOpenApi: runOpenApi,
            RunApiClients: runApiClients);
    }

    private static List<string> ResolveReleaseBuildTargets(
        IReadOnlyList<string> normalizedFiles,
        bool hasGlobalMsBuild,
        PreflightEnvironment environment)
    {
        if (hasGlobalMsBuild)
        {
            return [SolutionFile];
        }

        var projects = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in normalizedFiles)
        {
            if (IsCsprojFile(file))
            {
                projects.Add(file);
                continue;
            }

            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".props", StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? nearest = environment.FindNearestCsproj(file);
            if (!string.IsNullOrWhiteSpace(nearest))
            {
                projects.Add(NormalizePath(nearest));
            }
        }

        return [.. projects];
    }

    internal static bool IsJsTsFile(string relativePath) =>
        JsTsExtensions.Contains(Path.GetExtension(relativePath));

    internal static bool IsGlobalMsBuildFile(string relativePath)
    {
        string fileName = Path.GetFileName(relativePath);
        return GlobalMsBuildFiles.Contains(fileName);
    }

    internal static bool IsCsprojFile(string relativePath) =>
        relativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);

    internal static bool IsOpenApiArtifactPath(string relativePath) =>
        relativePath.StartsWith("docs/openapi/", StringComparison.OrdinalIgnoreCase) ||
        relativePath.StartsWith("docs/api/", StringComparison.OrdinalIgnoreCase) ||
        relativePath.StartsWith("packages/tooling_core/src/Cadence.OpenApiExporter/", StringComparison.OrdinalIgnoreCase);

    internal static string NormalizePath(string path)
    {
        string normalized = path.Trim().Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return normalized;
    }
}
