using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Primitives;
using Cadence.ToolingCore.Services;
using Cadence.Topology;

using Spectre.Console;

namespace Cadence.Cli.Commands;

public static class DevCommand
{
    public static void Configure(Command command)
    {
        var profileOption = new Option<string?>("--profile", "-p")
        {
            Description = "Stack profile to run: 'full' (all 18 .NET hosts + web + subject-portal) or 'core' (6 core backend hosts + web)",
        };
        var connectionOption = new Option<string?>("--connection-string")
        {
            Description = "Existing PostgreSQL connection string (skips starting the local postgres container)",
        };
        var oidcAuthorityOption = new Option<string?>("--oidc-authority")
        {
            Description = "Existing Keycloak realm URL such as http://localhost:8080/realms/cadence (skips starting the local keycloak container)",
        };
        var dryRunOption = new Option<bool>("--dry-run")
        {
            Description = "Validate configuration and print the resolved orchestration plan without starting containers or processes",
        };

        command.Options.Add(profileOption);
        command.Options.Add(connectionOption);
        command.Options.Add(oidcAuthorityOption);
        command.Options.Add(dryRunOption);

        command.SetAction(result => Execute(
            result.GetValue(profileOption),
            result.GetValue(connectionOption),
            result.GetValue(oidcAuthorityOption),
            result.GetValue(dryRunOption)));
    }

    public static int Execute(
        string? profile = null,
        string? connectionString = null,
        string? oidcAuthority = null,
        bool dryRun = false)
    {
        string repoRoot = QualityGateOrchestrator.FindRepoRoot();
        string gatewayProject = Path.Combine(repoRoot, "apps", "gateway", "src", "Cadence.Apps.Gateway.csproj");
        if (!File.Exists(gatewayProject))
        {
            AnsiConsole.MarkupLine($"[red]Cannot find apps/gateway/src/Cadence.Apps.Gateway.csproj under {Markup.Escape(repoRoot)}. Run 'cadence dev' from the repository.[/]");
            return 1;
        }

        var settings = new Dictionary<string, string?>(DevStackPlan.ReadProcessEnvironment(), StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            settings["profile"] = profile;
        }

        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            settings["ConnectionStrings:cadence"] = connectionString;
        }

        if (!string.IsNullOrWhiteSpace(oidcAuthority))
        {
            settings["AppHost:OidcAuthority"] = oidcAuthority;
        }

        DevStackPlan plan;
        try
        {
            plan = DevStackPlan.Build(repoRoot, settings, requireSecrets: !dryRun);
        }
        catch (InvalidOperationException ex)
        {
            AnsiConsole.MarkupLine($"[red]{Markup.Escape(ex.Message)}[/]");
            return 1;
        }

        if (dryRun)
        {
            int routedCount = ServiceTopology.Services.Count;
            DevStackRunner.WriteDryRunSummary(plan);
            AnsiConsole.MarkupLine($"\n[grey]Gateway port {ServiceTopology.GatewayPort} routes {routedCount} topology services; subprocess runner ready via {nameof(ProcessPrimitives)}.[/]");
            return 0;
        }

        try
        {
            return DevStackRunner.RunAsync(repoRoot, plan).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or FileNotFoundException)
        {
            AnsiConsole.MarkupLine($"[red]{Markup.Escape(ex.Message)}[/]");
            return 1;
        }
    }
}
