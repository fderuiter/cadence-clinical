using System;
using System.Collections.Generic;

namespace Cadence.Cli.Services;

public static partial class CiPlan
{
    /// <summary>Active 2+8 runtime container targets scanned by <c>.github/workflows/ci.yml</c> on pushes and default runs.</summary>
    public static IReadOnlyList<CiContainerScanTarget> ActiveContainerScanTargets { get; } =
    [
        new("gateway", ".", "docker/Dockerfile.dotnet", "gateway"),
        new("platform-host", ".", "docker/Dockerfile.dotnet", "platform-host"),
        new("beacon-portal", ".", "docker/Dockerfile.dotnet", "beacon-portal"),
        new("kernel-api", ".", "docker/Dockerfile.dotnet", "kernel-api"),
        new("sce-python", "docker/sce/python", "docker/sce/python/Dockerfile", ""),
        new("sce-r", "docker/sce/r", "docker/sce/r/Dockerfile", ""),
    ];

    /// <summary>Full container matrix targets scanned by <c>.github/workflows/nightly-assurance.yml</c> (and targeted by <c>ci.yml</c> when modified).</summary>
    public static IReadOnlyList<CiContainerScanTarget> ContainerScanTargets { get; } =
    [
        new("gateway", ".", "docker/Dockerfile.dotnet", "gateway"),
        new("designer", ".", "docker/Dockerfile.dotnet", "designer"),
        new("platform-host", ".", "docker/Dockerfile.dotnet", "platform-host"),
        new("beacon-portal", ".", "docker/Dockerfile.dotnet", "beacon-portal"),
        new("etmf", ".", "docker/Dockerfile.dotnet", "etmf"),
        new("interop", ".", "docker/Dockerfile.dotnet", "interop"),
        new("quality", ".", "docker/Dockerfile.dotnet", "quality"),
        new("notifications", ".", "docker/Dockerfile.dotnet", "notifications"),
        new("ctms", ".", "docker/Dockerfile.dotnet", "ctms"),
        new("safety", ".", "docker/Dockerfile.dotnet", "safety"),
        new("tickets", ".", "docker/Dockerfile.dotnet", "tickets"),
        new("eisf", ".", "docker/Dockerfile.dotnet", "eisf"),
        new("econsent", ".", "docker/Dockerfile.dotnet", "econsent"),
        new("org", ".", "docker/Dockerfile.dotnet", "org"),
        new("fileshare", ".", "docker/Dockerfile.dotnet", "fileshare"),
        new("imaging", ".", "docker/Dockerfile.dotnet", "imaging"),
        new("knowledge", ".", "docker/Dockerfile.dotnet", "knowledge"),
        new("payments", ".", "docker/Dockerfile.dotnet", "payments"),
        new("kernel-api", ".", "docker/Dockerfile.dotnet", "kernel-api"),
        new("sce-python", "docker/sce/python", "docker/sce/python/Dockerfile", ""),
        new("sce-r", "docker/sce/r", "docker/sce/r/Dockerfile", ""),
    ];

    /// <summary>
    /// File globs in <c>.github/workflows/ci.yml</c> (<c>classify</c>) excluded from setting <c>container_scan=true</c> on pull requests and merge-group runs.
    /// </summary>
    public static IReadOnlyList<string> ContainerScanExcludedGlobs { get; } =
    [
        "packages/cli/**/*.cs",
    ];

    /// <summary>
    /// File globs in <c>.github/workflows/ci.yml</c> (<c>classify</c>) that set <c>container_scan=true</c> on pull requests and merge-group runs.
    /// </summary>
    public static IReadOnlyList<string> ContainerScanTriggerGlobs { get; } =
    [
        "docker/Dockerfile.dotnet",
        "docker/sce/python/*",
        "docker/sce/r/*",
        "Dockerfile*",
        "*/Dockerfile*",
        ".dockerignore",
        ".github/workflows/ci.yml",
        ".config/dotnet-tools.json",
        "Cadence.slnx",
        "global.json",
        ".editorconfig",
        "BannedSymbols.txt",
        "tests/architecture/BannedSymbols.Http.txt",
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Packages.props",
        "NuGet.Config",
        "*.csproj",
        "apps/**/*.cs",
        "packages/**/*.cs",
        "platform/**/*.cs",
        "products/**/*.cs",
    ];

    /// <summary>Whether a repository-relative path matches <see cref="ContainerScanTriggerGlobs"/> (and not <see cref="ContainerScanExcludedGlobs"/>) as bash <c>case</c> evaluates them.</summary>
    public static bool IsContainerScanTrigger(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = path.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        normalized = normalized.TrimStart('/');
        if (normalized.Length == 0)
        {
            return false;
        }

        if (normalized.StartsWith("packages/cli/", StringComparison.Ordinal)
            && normalized["packages/cli/".Length..].Contains('/', StringComparison.Ordinal)
            && normalized.EndsWith(".cs", StringComparison.Ordinal))
        {
            return false;
        }

        return normalized == "docker/Dockerfile.dotnet"
            || normalized.StartsWith("docker/sce/python/", StringComparison.Ordinal)
            || normalized.StartsWith("docker/sce/r/", StringComparison.Ordinal)
            || normalized.StartsWith("Dockerfile", StringComparison.Ordinal)
            || normalized.Contains("/Dockerfile", StringComparison.Ordinal)
            || normalized.EndsWith(".csproj", StringComparison.Ordinal)
            || (normalized.StartsWith("apps/", StringComparison.Ordinal)
                && normalized["apps/".Length..].Contains('/', StringComparison.Ordinal)
                && normalized.EndsWith(".cs", StringComparison.Ordinal))
            || (normalized.StartsWith("packages/", StringComparison.Ordinal)
                && normalized["packages/".Length..].Contains('/', StringComparison.Ordinal)
                && normalized.EndsWith(".cs", StringComparison.Ordinal))
            || (normalized.StartsWith("platform/", StringComparison.Ordinal)
                && normalized["platform/".Length..].Contains('/', StringComparison.Ordinal)
                && normalized.EndsWith(".cs", StringComparison.Ordinal))
            || (normalized.StartsWith("products/", StringComparison.Ordinal)
                && normalized["products/".Length..].Contains('/', StringComparison.Ordinal)
                && normalized.EndsWith(".cs", StringComparison.Ordinal))
            || normalized is ".dockerignore"
                or ".github/workflows/ci.yml"
                or ".config/dotnet-tools.json"
                or "Cadence.slnx"
                or "global.json"
                or ".editorconfig"
                or "BannedSymbols.txt"
                or "tests/architecture/BannedSymbols.Http.txt"
                or "Directory.Build.props"
                or "Directory.Build.targets"
                or "Directory.Packages.props"
                or "NuGet.Config";
    }
}
