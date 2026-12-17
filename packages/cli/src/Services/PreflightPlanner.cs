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
    public const string SolutionFile = "Cadence.slnx";
    public const string ArchitectureTestsProject = "tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj";
    public const string FileSizeSentinelFilter = "FullyQualifiedName~PackageFileSizeSentinelTests";
    public const int MaxScopedReleaseBuildProjects = 10;

    private static readonly HashSet<string> JsTsExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js", ".jsx", ".mjs", ".cjs", ".ts", ".tsx", ".mts", ".cts", ".vue",
    };

    private static readonly HashSet<string> GlobalMsBuildFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cadence.slnx",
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
                ExistingChangedFiles: [],
                CSharpFormatFiles: [],
                RunWhitespaceFormat: true,
                FormatEntireSolution: true,
                ReleaseBuildTargets: [SolutionFile],
                RunFileSizeSentinel: true,
                RunSecurityAndDeid: true,
                RunFrontendChecks: true,
                FrontendPrettierFiles: [],
                FrontendEslintFiles: [],
                FrontendTypecheckFiles: [],
                TypecheckFullScope: true,
                RunOpenApi: true,
                OpenApiFullScope: true,
                RunApiClients: true,
                ApiClientsFullScope: true);
        }

        var allChanged = changedFiles
            .Select(NormalizePath)
            .Where(static path => !string.IsNullOrEmpty(path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        var existingFiles = allChanged
            .Where(environment.FileExists)
            .ToList();

        var deletedFiles = allChanged
            .Where(path => !environment.FileExists(path))
            .ToList();

        var existingCSharpFiles = existingFiles
            .Where(IsCSharpFile)
            .ToList();

        bool hasGlobalMsBuild = allChanged.Any(IsGlobalMsBuildFile);
        bool formatEntireSolution = hasGlobalMsBuild;
        List<string> csharpFormatFiles = formatEntireSolution ? [] : existingCSharpFiles;
        bool runWhitespaceFormat = formatEntireSolution || existingCSharpFiles.Count > 0;

        var releaseBuildTargets = ResolveReleaseBuildTargets(allChanged, hasGlobalMsBuild, environment);

        bool hasJsTsFiles = allChanged.Any(IsJsTsFile);
        var prettierFiles = hasJsTsFiles
            ? existingFiles.Where(f => FrontendQualityGateService.SupportedPrettierExtensions.Contains(Path.GetExtension(f))).ToList()
            : [];
        var eslintFiles = hasJsTsFiles
            ? existingFiles.Where(f => FrontendQualityGateService.SupportedEslintExtensions.Contains(Path.GetExtension(f))).ToList()
            : [];
        var typecheckFiles = hasJsTsFiles
            ? existingFiles.Where(f => FrontendQualityGateService.SupportedTypecheckExtensions.Contains(Path.GetExtension(f))).ToList()
            : [];
        bool typecheckFullScope = hasJsTsFiles &&
            (typecheckFiles.Count == 0 ||
             deletedFiles.Any(f => FrontendQualityGateService.SupportedTypecheckExtensions.Contains(Path.GetExtension(f))));

        bool hasOpenApiDocChange = allChanged.Any(IsOpenApiArtifactPath);
        bool hasBackendOpenApiChange = (allChanged.Any(IsCSharpFile) || hasGlobalMsBuild || allChanged.Any(IsCsprojFile))
            && environment.AffectsBackendOpenApi(allChanged);
        bool runOpenApi = hasOpenApiDocChange || hasBackendOpenApiChange;
        bool openApiFullScope = runOpenApi &&
            (existingFiles.Count == 0 ||
             deletedFiles.Any(IsOpenApiArtifactPath) ||
             deletedFiles.Any(f => IsCSharpFile(f) || IsCsprojFile(f) || IsGlobalMsBuildFile(f)));

        bool runApiClients = runOpenApi || allChanged.Any(environment.AffectsApiClients);
        bool apiClientsFullScope = runApiClients &&
            (existingFiles.Count == 0 ||
             openApiFullScope ||
             hasBackendOpenApiChange ||
             allChanged.Any(f => IsOpenApiArtifactPath(f) && !environment.AffectsApiClients(f)) ||
             deletedFiles.Any(environment.AffectsApiClients) ||
             !existingFiles.Any(environment.AffectsApiClients));

        return new PreflightPlan(
            EffectiveBaseRef: effectiveBaseRef,
            IsFullScope: false,
            ChangedFiles: allChanged,
            ExistingChangedFiles: existingFiles,
            CSharpFormatFiles: csharpFormatFiles,
            RunWhitespaceFormat: runWhitespaceFormat,
            FormatEntireSolution: formatEntireSolution,
            ReleaseBuildTargets: releaseBuildTargets,
            RunFileSizeSentinel: true,
            RunSecurityAndDeid: true,
            RunFrontendChecks: hasJsTsFiles,
            FrontendPrettierFiles: prettierFiles,
            FrontendEslintFiles: eslintFiles,
            FrontendTypecheckFiles: typecheckFiles,
            TypecheckFullScope: typecheckFullScope,
            RunOpenApi: runOpenApi,
            OpenApiFullScope: openApiFullScope,
            RunApiClients: runApiClients,
            ApiClientsFullScope: apiClientsFullScope);
    }

    private static List<string> ResolveReleaseBuildTargets(
        IReadOnlyList<string> allChangedFiles,
        bool hasGlobalMsBuild,
        PreflightEnvironment environment)
    {
        if (hasGlobalMsBuild)
        {
            return [SolutionFile];
        }

        var projects = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in allChangedFiles)
        {
            if (IsCsprojFile(file))
            {
                if (!environment.FileExists(file))
                {
                    return [SolutionFile];
                }

                projects.Add(file);
                continue;
            }

            if (!IsCSharpFile(file) &&
                !file.EndsWith(".props", StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var resolved = environment.FindNearestCsprojs(file)
                .Where(static p => !string.IsNullOrWhiteSpace(p))
                .Select(NormalizePath)
                .ToList();
            if (resolved.Count == 0)
            {
                return [SolutionFile];
            }

            foreach (string project in resolved)
            {
                projects.Add(project);
            }
        }

        if (projects.Count == 0)
        {
            return [];
        }

        foreach (string dependent in environment.FindReverseDependentProjects(projects)
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Select(NormalizePath))
        {
            projects.Add(dependent);
        }

        if (projects.Count > MaxScopedReleaseBuildProjects)
        {
            return [SolutionFile];
        }

        return [.. projects];
    }

    internal static bool IsCSharpFile(string relativePath) =>
        relativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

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
