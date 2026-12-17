using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Globalization;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using Spectre.Console;

namespace Cadence.Cli.Commands;

/// <summary>
/// <c>cadence preflight</c>: one-command local pre-PR gate that runs the exact formatting, Release analyzer build,
/// file-size sentinel, security/deid, frontend-governed, and OpenAPI/API-client checks scoped to <c>--base</c> (or <c>--all</c>).
/// </summary>
public static class PreflightCommand
{
    public static void Configure(Command command)
    {
        var baseRef = new Option<string>("--base")
        {
            Description = "Base Git ref to scope changed files against (default: origin/main).",
            DefaultValueFactory = _ => GitRevisionScopeService.DefaultBaseRef,
        };
        var all = new Option<bool>("--all")
        {
            Description = "Run full-solution preflight checks (Cadence.slnx whitespace/Release build and all security/deid, frontend, and OpenAPI checks).",
        };
        var failFast = new Option<bool>("--fail-fast")
        {
            Description = "Stop after the first failing preflight check.",
        };
        var list = new Option<bool>("--list")
        {
            Description = "Print the planned preflight checks for the current scope without running them.",
        };

        baseRef.Validators.Add(CheckCommand.RejectOptionLikeTokens);

        command.Options.Add(baseRef);
        command.Options.Add(all);
        command.Options.Add(failFast);
        command.Options.Add(list);
        command.SetAction(result => Execute(
            new PreflightOptions(
                BaseRef: result.GetValue(baseRef) ?? GitRevisionScopeService.DefaultBaseRef,
                All: result.GetValue(all),
                FailFast: result.GetValue(failFast)),
            list: result.GetValue(list)));
    }

    public static int Execute(
        PreflightOptions options,
        bool list = false,
        PreflightEnvironment? environment = null)
    {
        environment ??= PreflightEnvironment.Create(
            QualityGateOrchestrator.FindRepoRoot(),
            (name, commandLine) =>
            {
                AnsiConsole.WriteLine();
                AnsiConsole.MarkupLine($"[bold cyan]==> preflight / {Markup.Escape(name)}[/]");
                AnsiConsole.MarkupLine($"[grey]$ {Markup.Escape(commandLine)}[/]");
            });

        string effectiveBaseRef = GitRevisionScopeService.NormalizeBaseRef(options.BaseRef);
        IReadOnlyList<string> changedFiles = [];

        if (!options.All)
        {
            var diff = environment.ResolveChangedFiles(effectiveBaseRef);
            if (!diff.Succeeded)
            {
                AnsiConsole.MarkupLine($"[red]{Markup.Escape(diff.ErrorMessage ?? $"Could not resolve base ref '{effectiveBaseRef}'.")}[/]");
                return 1;
            }

            effectiveBaseRef = diff.EffectiveBaseRef;
            changedFiles = diff.ChangedFiles;
        }

        var plan = PreflightPlanner.BuildPlan(options, effectiveBaseRef, changedFiles, environment);
        if (list)
        {
            PrintPlan(plan);
            return 0;
        }

        var results = PreflightRunner.Run(plan, options, environment);
        PrintSummary(results);
        return results.Any(r => r.Outcome == PreflightOutcome.Failed) ? 1 : 0;
    }

    public static IReadOnlyList<(string Name, bool WillRun, string Detail, string SkipReason)> DescribePlan(PreflightPlan plan) =>
    [
        ("dotnet-format", plan.RunWhitespaceFormat,
            plan.FormatEntireSolution || plan.CSharpFormatFiles.Count == 0
                ? PreflightPlanner.SolutionFile
                : $"{plan.CSharpFormatFiles.Count} C# file(s)",
            "no C# files changed"),
        ("release-build", plan.ReleaseBuildTargets.Count > 0,
            string.Join(", ", plan.ReleaseBuildTargets),
            "no .NET projects touched"),
        ("file-size-sentinel", plan.RunFileSizeSentinel,
            "PackageFileSizeSentinelTests",
            "skipped"),
        ("security", plan.RunSecurityAndDeid, plan.IsFullScope ? "all" : $"--base {plan.EffectiveBaseRef}", "skipped"),
        ("deid", plan.RunSecurityAndDeid, plan.IsFullScope ? "all" : $"--base {plan.EffectiveBaseRef}", "skipped"),
        ("prettier", plan.RunFrontendChecks && (plan.IsFullScope || plan.FrontendPrettierFiles.Count > 0),
            plan.IsFullScope ? "all" : $"{plan.FrontendPrettierFiles.Count} file(s)",
            "no Prettier-governed files touched"),
        ("eslint", plan.RunFrontendChecks && (plan.IsFullScope || plan.FrontendEslintFiles.Count > 0),
            plan.IsFullScope ? "all" : $"{plan.FrontendEslintFiles.Count} file(s)",
            "no ESLint-governed files touched"),
        ("typecheck", plan.RunFrontendChecks && (plan.IsFullScope || plan.TypecheckFullScope || plan.FrontendTypecheckFiles.Count > 0),
            plan.IsFullScope || plan.TypecheckFullScope ? "all" : $"{plan.FrontendTypecheckFiles.Count} file(s)",
            "no typecheck-governed files touched"),
        ("openapi", plan.RunOpenApi,
            plan.IsFullScope || plan.OpenApiFullScope ? "all" : $"{plan.ExistingChangedFiles.Count} changed file(s)",
            "no OpenAPI or API files touched"),
        ("api-clients", plan.RunApiClients,
            plan.IsFullScope || plan.ApiClientsFullScope ? "all" : $"{plan.ExistingChangedFiles.Count} changed file(s)",
            "no OpenAPI or API client files touched"),
    ];

    private static void PrintPlan(PreflightPlan plan)
    {
        string scopeHeader = plan.IsFullScope
            ? "full solution (--all)"
            : $"--base {plan.EffectiveBaseRef} ({plan.ChangedFiles.Count} changed file(s))";
        AnsiConsole.MarkupLine($"[bold]Preflight plan[/] [grey]({Markup.Escape(scopeHeader)})[/]");

        foreach (var (name, willRun, detail, skipReason) in DescribePlan(plan))
        {
            PrintPlanLine(name, willRun, detail, skipReason);
        }
    }

    private static void PrintPlanLine(string name, bool willRun, string detail, string skipReason)
    {
        string status = willRun ? "[cyan]run    [/]" : "[grey]skip   [/]";
        string note = willRun ? detail : skipReason;
        AnsiConsole.MarkupLine($"  {status} {Markup.Escape(name)}: [grey]{Markup.Escape(note)}[/]");
    }

    private static void PrintSummary(IReadOnlyList<PreflightCheckResult> results)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Preflight summary[/]");
        foreach (var result in results)
        {
            string outcome = result.Outcome switch
            {
                PreflightOutcome.Passed => "[green]passed [/]",
                PreflightOutcome.Failed => "[red]FAILED [/]",
                _ => "[yellow]skipped[/]",
            };
            string time = result.Duration == TimeSpan.Zero
                ? string.Empty
                : $" ({result.Duration.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)}s)";
            string note = string.IsNullOrEmpty(result.Note) ? string.Empty : $": {result.Note}";
            AnsiConsole.MarkupLine($"  {outcome} {Markup.Escape($"{result.Name}{time}{note}")}");
        }

        int passed = results.Count(r => r.Outcome == PreflightOutcome.Passed);
        int failed = results.Count(r => r.Outcome == PreflightOutcome.Failed);
        int skipped = results.Count(r => r.Outcome == PreflightOutcome.Skipped);
        string verdict = failed > 0 ? "[bold red]Preflight failed[/]" : "[bold green]Preflight passed[/]";
        AnsiConsole.MarkupLine(
            $"\n{verdict}: {passed.ToString(CultureInfo.InvariantCulture)} passed, "
            + $"{failed.ToString(CultureInfo.InvariantCulture)} failed, "
            + $"{skipped.ToString(CultureInfo.InvariantCulture)} skipped.");
    }
}
