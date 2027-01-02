#nullable enable

using System;
using System.CommandLine;
using System.IO;

using Cadence.Cli.Services;
using Cadence.Kernel.Time;
using Cadence.ToolingCore.Services;

using Spectre.Console;

namespace Cadence.Cli.Commands;

/// <summary>
/// CLI subcommand <c>cadence gxp sbom</c> for deterministic, Native AOT-safe CycloneDX 1.6 source SBOM generation
/// (<c>ADR-SECURITY-20261219</c>).
/// </summary>
public static class GxPSbomCommands
{
    /// <summary>Configures <c>cadence gxp sbom</c>.</summary>
    public static void Configure(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var ecosystemOption = new Option<string>("--ecosystem")
        {
            Description = "Target package ecosystem to inventory (supported: dotnet).",
            Required = true,
        };
        var outputOption = new Option<string>("--output")
        {
            Description = "Output file path for the generated CycloneDX 1.6 JSON SBOM.",
            Required = true,
        };
        var repoRootOption = new Option<string?>("--repo-root")
        {
            Description = "Optional repository root path (defaults to discovering Cadence.slnx).",
        };
        var componentVersionOption = new Option<string?>("--component-version")
        {
            Description = "Optional root component SemVer for tagged releases (defaults to 0.0.0-dev).",
        };

        command.Options.Add(ecosystemOption);
        command.Options.Add(outputOption);
        command.Options.Add(repoRootOption);
        command.Options.Add(componentVersionOption);

        command.SetAction(parseResult =>
        {
            string ecosystem = parseResult.GetValue(ecosystemOption)!.Trim();
            string outputPath = parseResult.GetValue(outputOption)!.Trim();
            string? repoRootArg = parseResult.GetValue(repoRootOption);
            string? componentVersion = parseResult.GetValue(componentVersionOption);

            if (!string.Equals(ecosystem, "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                AnsiConsole.MarkupLine(
                    $"[red]FAIL[/] Unsupported SBOM ecosystem '{Markup.Escape(ecosystem)}'. Supported values: dotnet.");
                return 1;
            }

            string repoRoot = string.IsNullOrWhiteSpace(repoRootArg)
                ? QualityGateOrchestrator.FindRepoRoot()
                : Path.GetFullPath(repoRootArg);

            var result = DotNetSbomGeneratorService.Generate(
                repoRoot,
                outputPath,
                componentVersion,
                SystemClock.Instance);

            if (!result.Succeeded)
            {
                AnsiConsole.MarkupLine(
                    $"[red]FAIL[/] CycloneDX 1.6 .NET SBOM generation failed ({result.Errors.Count} error(s)):");
                foreach (string error in result.Errors)
                {
                    AnsiConsole.MarkupLine($"  - {Markup.Escape(error)}");
                }

                return 1;
            }

            AnsiConsole.MarkupLine(
                $"[green]PASS[/] Generated CycloneDX 1.6 .NET SBOM: {result.ComponentCount} components, {result.DirectDependencyCount} direct dependencies, {result.DependencyEdgeCount} dependency edges ({Markup.Escape(result.OutputPath)}).");
            return 0;
        });
    }
}
