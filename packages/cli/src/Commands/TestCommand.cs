using System.CommandLine;
using System.Diagnostics;
using System.IO;

using Cadence.Compliance;

using Spectre.Console;

namespace Cadence.Cli.Commands;

public static class TestCommand
{
    public static void Configure(Command command)
    {
        var fast = new Option<bool>("--fast", "-f") { Description = "Run every test except the integration tests" };
        var integration = new Option<bool>("--integration", "-i") { Description = "Run only the discovered PostgreSQL integration test projects" };
        command.Options.Add(fast);
        command.Options.Add(integration);
        command.SetAction(result => Execute(result.GetValue(fast), result.GetValue(integration)));
    }

    private static int Execute(bool fast, bool integration)
    {
        string repoRoot = Cadence.Cli.Services.QualityGateOrchestrator.FindRepoRoot();

        if (integration && !fast)
        {
            var integrationProjects = SolutionTestDiscovery.DiscoverByTiers(repoRoot, CadenceTestTier.Integration);
            if (integrationProjects.Count == 0)
            {
                AnsiConsole.MarkupLine("[red]No integration test projects discovered in Cadence.slnx.[/]");
                return 1;
            }

            int overallExit = 0;
            foreach (var project in integrationProjects)
            {
                int exit = RunDotnetTest(repoRoot, project.RelativeProjectPath, "");
                if (exit != 0)
                {
                    overallExit = exit;
                }
            }

            return overallExit;
        }

        string filter = fast ? "--filter \"Category!=Integration\"" : "";
        return RunDotnetTest(repoRoot, "Cadence.slnx", filter);
    }

    private static int RunDotnetTest(string repoRoot, string target, string filter)
    {
        AnsiConsole.MarkupLine($"[cyan]Executing .NET tests: {Markup.Escape($"{target} {filter}".Trim())}...[/]\n");

        string targetPath = Path.Combine(repoRoot, target);
        var psi = new ProcessStartInfo("dotnet", $"test \"{targetPath}\" {filter}".Trim())
        {
            WorkingDirectory = repoRoot,
            UseShellExecute = false
        };

        using var proc = Process.Start(psi);
        if (proc == null) return 1;
        proc.WaitForExit();
        return proc.ExitCode;
    }
}
