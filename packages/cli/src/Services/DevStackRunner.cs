using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Cadence.ToolingCore.Primitives;
using Cadence.ToolingCore.Services;

using Spectre.Console;

namespace Cadence.Cli.Services;

/// <summary>
/// Starts and supervises the local Cadence stack defined by <see cref="DevStackPlan"/> using
/// <see cref="ProcessPrimitives"/> without requiring any Aspire SDK or dashboard binary.
/// </summary>
internal static class DevStackRunner
{
    public static void WriteDryRunSummary(DevStackPlan plan)
    {
        AnsiConsole.MarkupLine($"[bold cyan]Cadence dev stack plan[/] [grey](profile={Markup.Escape(plan.Profile)}, environment={Markup.Escape(plan.EnvironmentName)})[/]");
        AnsiConsole.MarkupLine($"  Database: {(plan.UsesExternalDatabase ? "[green]external[/]" : "[yellow]docker container[/]")}");
        AnsiConsole.MarkupLine($"  OIDC:     {(plan.UsesExternalOidc ? $"[green]external[/] ({Markup.Escape(plan.OidcAuthority)})" : $"[yellow]docker container[/] ({Markup.Escape(plan.OidcAuthority)})")}");

        if (plan.Containers.Count > 0)
        {
            AnsiConsole.MarkupLine("\n[bold]Containers:[/]");
            foreach (DevContainerSpec container in plan.Containers)
            {
                string ports = string.Join(", ", container.Ports.Select(p => $"{p.HostPort}:{p.ContainerPort}"));
                AnsiConsole.MarkupLine($"  - [cyan]{Markup.Escape(container.Name)}[/] ({Markup.Escape(container.Image)}) -> {Markup.Escape(ports)}");
            }
        }

        AnsiConsole.MarkupLine("\n[bold].NET hosts:[/]");
        foreach (DevProjectSpec project in plan.Projects)
        {
            AnsiConsole.MarkupLine($"  - [cyan]{Markup.Escape(project.Name)}[/] ({Markup.Escape(project.ProjectPath)}) -> http://localhost:{project.Port}{Markup.Escape(project.HealthPath)}");
        }

        AnsiConsole.MarkupLine("\n[bold]Vite web apps:[/]");
        foreach (DevViteAppSpec vite in plan.ViteApps)
        {
            AnsiConsole.MarkupLine($"  - [cyan]{Markup.Escape(vite.Name)}[/] ({Markup.Escape(vite.WorkingDirectory)}) -> http://localhost:{vite.Port}{Markup.Escape(vite.HealthPath)}");
        }
    }

    public static async Task<int> RunAsync(string repoRoot, DevStackPlan plan, CancellationToken externalCancellation = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellation);
        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;

        PosixSignalRegistration? sigtermRegistration = null;
        if (!OperatingSystem.IsWindows())
        {
            sigtermRegistration = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
            {
                ctx.Cancel = true;
                cts.Cancel();
            });
        }

        var startedContainers = new List<string>();
        var startedProcesses = new List<(string Name, Process Process)>();
        using var httpClient = new HttpClient(new SocketsHttpHandler())
        {
            Timeout = TimeSpan.FromSeconds(3),
        };

        try
        {
            foreach (DevContainerSpec container in plan.Containers)
            {
                await StartContainerAsync(repoRoot, container, startedContainers, httpClient, cts.Token).ConfigureAwait(false);
            }

            // Start kernel first when present so tenant bootstrap and migrations run ahead of downstream callers,
            // then start remaining backend services, then the gateway, and finally Vite web apps.
            IEnumerable<DevProjectSpec> orderedProjects = plan.Projects
                .OrderBy(p => p.Name switch
                {
                    "kernel" => 0,
                    "gateway" => 2,
                    _ => 1,
                })
                .ThenBy(p => p.Port);

            foreach (DevProjectSpec project in orderedProjects)
            {
                Process proc = StartDotNetProject(repoRoot, project);
                startedProcesses.Add((project.Name, proc));
            }

            foreach (DevViteAppSpec vite in plan.ViteApps)
            {
                Process proc = StartViteApp(repoRoot, vite);
                startedProcesses.Add((vite.Name, proc));
            }

            foreach (DevProjectSpec project in orderedProjects)
            {
                string healthUrl = $"http://localhost:{project.Port}{project.HealthPath}";
                await WaitForHttpReadyAsync(httpClient, project.Name, healthUrl, TimeSpan.FromMinutes(5), startedProcesses, cts.Token)
                    .ConfigureAwait(false);
                AnsiConsole.MarkupLine($"[green]ready[/] {Markup.Escape(project.Name)} ({Markup.Escape(healthUrl)})");
            }

            foreach (DevViteAppSpec vite in plan.ViteApps)
            {
                string healthUrl = $"http://localhost:{vite.Port}{vite.HealthPath}";
                await WaitForHttpReadyAsync(httpClient, vite.Name, healthUrl, TimeSpan.FromMinutes(3), startedProcesses, cts.Token)
                    .ConfigureAwait(false);
                AnsiConsole.MarkupLine($"[green]ready[/] {Markup.Escape(vite.Name)} ({Markup.Escape(healthUrl)})");
            }

            AnsiConsole.MarkupLine($"\n[bold green]Cadence '{Markup.Escape(plan.Profile)}' stack is running.[/] Press Ctrl+C to stop.");

            while (!cts.IsCancellationRequested)
            {
                foreach ((string name, Process proc) in startedProcesses)
                {
                    if (proc.HasExited)
                    {
                        AnsiConsole.MarkupLine($"[red]Process '{Markup.Escape(name)}' exited unexpectedly with code {proc.ExitCode}.[/]");
                        return proc.ExitCode == 0 ? 1 : proc.ExitCode;
                    }
                }

                await Task.Delay(1000, cts.Token).ConfigureAwait(false);
            }

            return 0;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            AnsiConsole.MarkupLine("\n[yellow]Stopping Cadence local stack...[/]");
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            sigtermRegistration?.Dispose();
            StopAllProcesses(startedProcesses);
            await StopAllContainersAsync(repoRoot, startedContainers).ConfigureAwait(false);
        }
    }

    private static async Task StartContainerAsync(
        string repoRoot,
        DevContainerSpec spec,
        List<string> startedContainers,
        HttpClient httpClient,
        CancellationToken cancellationToken)
    {
        AnsiConsole.MarkupLine($"[cyan]Starting container[/] {Markup.Escape(spec.Name)} ({Markup.Escape(spec.Image)})...");

        ProcessStartInfo removeExisting = ProcessPrimitives.CreateStartInfo(
            "docker",
            repoRoot,
            ["rm", "--force", "--volumes", spec.ContainerName]);
        _ = await ProcessPrimitives.RunCapturedAsync(removeExisting, cancellationToken).ConfigureAwait(false);

        var runArgs = new List<string> { "run", "--detach", "--rm", "--name", spec.ContainerName };
        foreach ((int hostPort, int containerPort) in spec.Ports)
        {
            runArgs.Add("--publish");
            runArgs.Add($"127.0.0.1:{hostPort}:{containerPort}");
        }

        foreach (KeyValuePair<string, string> env in spec.Environment)
        {
            runArgs.Add("--env");
            runArgs.Add($"{env.Key}={env.Value}");
        }

        foreach (string bind in spec.BindMounts)
        {
            runArgs.Add("--volume");
            runArgs.Add(bind);
        }

        runArgs.Add(spec.Image);
        runArgs.AddRange(spec.Arguments);

        ProcessOutput runOutput = await ProcessPrimitives.RunCapturedAsync(
            ProcessPrimitives.CreateStartInfo("docker", repoRoot, runArgs),
            cancellationToken).ConfigureAwait(false);

        if (runOutput.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Failed to start Docker container '{spec.Name}' (exit {runOutput.ExitCode}): {runOutput.Stderr.Trim()}");
        }

        startedContainers.Add(spec.ContainerName);

        if (spec.ReadinessProbe == "postgres")
        {
            await WaitForPostgresContainerAsync(repoRoot, spec.ContainerName, spec.Environment["POSTGRES_USER"], cancellationToken)
                .ConfigureAwait(false);
        }
        else if (!string.IsNullOrEmpty(spec.ReadinessProbe))
        {
            await WaitForHttpReadyAsync(httpClient, spec.Name, spec.ReadinessProbe, TimeSpan.FromMinutes(3), [], cancellationToken)
                .ConfigureAwait(false);
        }

        AnsiConsole.MarkupLine($"[green]ready[/] container {Markup.Escape(spec.Name)}");
    }

    private static async Task WaitForPostgresContainerAsync(
        string repoRoot,
        string containerName,
        string username,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromMinutes(2))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ProcessOutput probe = await ProcessPrimitives.RunCapturedAsync(
                ProcessPrimitives.CreateStartInfo("docker", repoRoot, ["exec", containerName, "pg_isready", "-h", "127.0.0.1", "-U", username, "-d", "cadence"]),
                cancellationToken).ConfigureAwait(false);
            if (probe.ExitCode == 0)
            {
                return;
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"PostgreSQL container '{containerName}' did not become ready within 120 seconds.");
    }

    private static Process StartDotNetProject(string repoRoot, DevProjectSpec spec)
    {
        string projectFullPath = Path.Combine(repoRoot, spec.ProjectPath);
        if (!File.Exists(projectFullPath))
        {
            throw new FileNotFoundException($"Cannot find service project '{spec.ProjectPath}'.", projectFullPath);
        }

        var env = spec.Environment.ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal);
        ProcessStartInfo psi = ProcessPrimitives.CreateStartInfo(
            "dotnet",
            repoRoot,
            ["run", "--no-launch-profile", "--project", projectFullPath],
            environment: env);
        psi.RedirectStandardOutput = false;
        psi.RedirectStandardError = false;

        return ProcessPrimitives.StartProcess(psi)
            ?? throw new InvalidOperationException($"Failed to start '{spec.Name}'.");
    }

    private static Process StartViteApp(string repoRoot, DevViteAppSpec spec)
    {
        var env = spec.Environment.ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal);
        ProcessStartInfo psi = ProcessPrimitives.CreateStartInfo(
            "pnpm",
            repoRoot,
            ["--filter", spec.FilterName, "dev", "--host", "localhost", "--port", spec.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)],
            environment: env);
        psi.RedirectStandardOutput = false;
        psi.RedirectStandardError = false;

        return ProcessPrimitives.StartProcess(psi)
            ?? throw new InvalidOperationException($"Failed to start Vite app '{spec.Name}'.");
    }

    private static async Task WaitForHttpReadyAsync(
        HttpClient httpClient,
        string resourceName,
        string url,
        TimeSpan timeout,
        List<(string Name, Process Process)> startedProcesses,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach ((string name, Process proc) in startedProcesses)
            {
                if (proc.HasExited && string.Equals(name, resourceName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Resource '{resourceName}' exited with code {proc.ExitCode} before becoming ready at {url}.");
                }
            }

            try
            {
                using HttpResponseMessage response = await httpClient.GetAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 200 and < 400)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Keep polling while listener starts.
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Per-request timeout; continue until overall budget expires.
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Timed out waiting for '{resourceName}' at {url}.");
    }

    private static void StopAllProcesses(List<(string Name, Process Process)> processes)
    {
        for (int i = processes.Count - 1; i >= 0; i--)
        {
            Process proc = processes[i].Process;
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(5000);
                }
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
            finally
            {
                proc.Dispose();
            }
        }
    }

    private static async Task StopAllContainersAsync(string repoRoot, List<string> containerNames)
    {
        foreach (string containerName in containerNames)
        {
            try
            {
                ProcessStartInfo psi = ProcessPrimitives.CreateStartInfo(
                    "docker",
                    repoRoot,
                    ["rm", "--force", "--volumes", containerName]);
                _ = await ProcessPrimitives.RunCapturedAsync(psi, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort cleanup during shutdown.
            }
        }
    }
}
