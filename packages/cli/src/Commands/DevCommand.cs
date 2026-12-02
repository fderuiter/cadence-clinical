using System;
using System.CommandLine;
using System.Runtime.InteropServices;
using System.Threading;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using Spectre.Console;

namespace Cadence.Cli.Commands;

/// <summary>
/// Native local stack orchestrator (<c>cadence dev</c>) supporting <c>full</c> and <c>core</c> profiles,
/// container fallbacks from <c>docker/docker-compose.yml</c>, and external PostgreSQL/Keycloak endpoints.
/// </summary>
public static class DevCommand
{
    public static void Configure(Command command)
    {
        var profileOption = new Option<string?>("--profile")
        {
            Description = "Orchestration profile ('full' or 'core'; defaults to AppHost__Profile or 'full')",
        };
        var connectionOption = new Option<string?>("--connection-string", "--connection", "-c")
        {
            Description = "Existing PostgreSQL connection string (replaces the fallback postgres container)",
        };
        var oidcAuthorityOption = new Option<string?>("--oidc-authority")
        {
            Description = "Existing Keycloak realm URL such as http://localhost:8080/realms/cadence (replaces the fallback keycloak container)",
        };
        var oidcAudienceOption = new Option<string?>("--oidc-audience")
        {
            Description = "Expected OIDC API audience (defaults to cadence-api)",
        };
        var dryRunOption = new Option<bool>("--dry-run")
        {
            Description = "Prints the resolved local orchestration plan and exits without starting containers or processes",
        };

        command.Options.Add(profileOption);
        command.Options.Add(connectionOption);
        command.Options.Add(oidcAuthorityOption);
        command.Options.Add(oidcAudienceOption);
        command.Options.Add(dryRunOption);

        command.SetAction(parseResult => Execute(
            parseResult.GetValue(profileOption),
            parseResult.GetValue(connectionOption),
            parseResult.GetValue(oidcAuthorityOption),
            parseResult.GetValue(oidcAudienceOption),
            parseResult.GetValue(dryRunOption)));
    }

    public static int Execute(
        string? profile = null,
        string? connectionString = null,
        string? oidcAuthority = null,
        string? oidcAudience = null,
        bool dryRun = false)
    {
        string repoRoot = QualityGateOrchestrator.FindRepoRoot();

        LocalDevPlan plan;
        try
        {
            plan = LocalDevOrchestrator.BuildPlan(new LocalDevOptions
            {
                RepoRoot = repoRoot,
                Profile = profile,
                ConnectionString = connectionString,
                OidcAuthority = oidcAuthority,
                OidcAudience = oidcAudience,
            });
        }
        catch (InvalidOperationException ex)
        {
            AnsiConsole.MarkupLine($"[red]{Markup.Escape(ex.Message)}[/]");
            return 1;
        }

        AnsiConsole.MarkupLine($"[bold cyan]Cadence local stack ({Markup.Escape(plan.Profile)} profile)[/]");
        Console.WriteLine(LocalDevOrchestrator.DescribePlan(plan));

        if (dryRun)
        {
            return 0;
        }

        using var cts = new CancellationTokenSource();
        using var sigterm = PosixSignalRegistration.Create(
            PosixSignal.SIGTERM,
            context =>
            {
                context.Cancel = true;
                cts.Cancel();
            });
        ConsoleCancelEventHandler onCancel = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };
        Console.CancelKeyPress += onCancel;

        try
        {
            return LocalDevOrchestrator.RunAsync(plan, repoRoot, Console.Out, cts.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            AnsiConsole.MarkupLine($"[red]{Markup.Escape(ex.Message)}[/]");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }
}
