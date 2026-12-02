using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

using Cadence.ToolingCore.Primitives;
using Cadence.Topology;

namespace Cadence.ToolingCore.Services;

public static partial class LocalDevOrchestrator
{
    public static async Task<int> RunAsync(
        LocalDevPlan plan,
        string repoRoot,
        TextWriter output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(output);

        var startedContainers = new List<string>();
        var startedProcesses = new List<(string Name, Process Process)>();
        using var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) };
        using var httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };

        try
        {
            foreach (LocalDevContainerSpec container in plan.Containers.Values)
            {
                string containerName = await StartContainerAsync(container, repoRoot, output, cancellationToken).ConfigureAwait(false);
                startedContainers.Add(containerName);
                await WaitForContainerAsync(container, containerName, httpClient, output, cancellationToken).ConfigureAwait(false);
            }

            foreach (LocalDevServiceSpec service in OrderedServices(plan))
            {
                string projectFullPath = Path.Combine(repoRoot, service.ProjectPath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(projectFullPath))
                {
                    await output.WriteLineAsync($"[dev] Missing service project: {service.ProjectPath}").ConfigureAwait(false);
                    return 1;
                }

                cancellationToken.ThrowIfCancellationRequested();
                await output.WriteLineAsync($"[dev] Building '{service.Name}' ({service.ProjectPath})...").ConfigureAwait(false);
                if (!ProcessPrimitives.TryRunCaptured(
                        "dotnet",
                        repoRoot,
                        ["build", service.ProjectPath, "--nologo", "-v", "quiet"],
                        out ProcessOutput buildOutput,
                        timeoutMilliseconds: 300_000)
                    || buildOutput.ExitCode != 0)
                {
                    string diagnostic = string.IsNullOrWhiteSpace(buildOutput.Stderr) ? buildOutput.Stdout : buildOutput.Stderr;
                    await output.WriteLineAsync(
                        $"[dev] Failed to build '{service.Name}' (exit {buildOutput.ExitCode.ToString(CultureInfo.InvariantCulture)}): {diagnostic}".Trim())
                        .ConfigureAwait(false);
                    return buildOutput.ExitCode == 0 ? 1 : buildOutput.ExitCode;
                }
            }

            foreach (LocalDevServiceSpec service in OrderedServices(plan))
            {
                var psi = ProcessPrimitives.CreateStartInfo(
                    "dotnet",
                    repoRoot,
                    ["run", "--no-build", "--no-launch-profile", "--project", service.ProjectPath]);
                foreach (var (key, value) in service.Environment)
                {
                    psi.Environment[key] = value;
                }

                Process process = StartManagedProcess(service.Name, psi, output);
                startedProcesses.Add((service.Name, process));
            }

            foreach (LocalDevFrontendSpec frontend in plan.Frontends.Values)
            {
                var psi = ProcessPrimitives.CreateStartInfo("pnpm", repoRoot, frontend.Arguments);
                foreach (var (key, value) in frontend.Environment)
                {
                    psi.Environment[key] = value;
                }

                Process process = StartManagedProcess(frontend.Name, psi, output);
                startedProcesses.Add((frontend.Name, process));
            }

            foreach (LocalDevServiceSpec service in OrderedServices(plan))
            {
                Process proc = startedProcesses.First(p => string.Equals(p.Name, service.Name, StringComparison.Ordinal)).Process;
                await WaitForHttpEndpointAsync(
                    service.Name,
                    $"{service.BaseUrl}{service.HealthPath}",
                    proc,
                    httpClient,
                    output,
                    TimeSpan.FromMinutes(5),
                    cancellationToken).ConfigureAwait(false);
            }

            foreach (LocalDevFrontendSpec frontend in plan.Frontends.Values)
            {
                Process proc = startedProcesses.First(p => string.Equals(p.Name, frontend.Name, StringComparison.Ordinal)).Process;
                await WaitForHttpEndpointAsync(
                    frontend.Name,
                    $"{frontend.BaseUrl}{frontend.HealthPath}",
                    proc,
                    httpClient,
                    output,
                    TimeSpan.FromMinutes(3),
                    cancellationToken).ConfigureAwait(false);
            }

            await output.WriteLineAsync(
                $"[dev] Stack ready (profile={plan.Profile}, gateway={LoopbackOrigin(ServiceTopology.GatewayPort)}, web={LoopbackOrigin(WebPort)}/cadence-clinical/). Press Ctrl+C to stop.")
                .ConfigureAwait(false);

            while (!cancellationToken.IsCancellationRequested)
            {
                foreach (var (name, process) in startedProcesses)
                {
                    if (process.HasExited)
                    {
                        await output.WriteLineAsync($"[dev] Process '{name}' exited unexpectedly with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}.")
                            .ConfigureAwait(false);
                        return process.ExitCode == 0 ? 1 : process.ExitCode;
                    }
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            }

            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        finally
        {
            await ShutdownAsync(startedProcesses, startedContainers, output).ConfigureAwait(false);
        }
    }

    private static IEnumerable<LocalDevServiceSpec> OrderedServices(LocalDevPlan plan)
    {
        if (plan.Services.TryGetValue("kernel", out LocalDevServiceSpec? kernel))
        {
            yield return kernel;
        }

        foreach (LocalDevServiceSpec service in plan.Services.Values
                     .Where(s => !string.Equals(s.Name, "kernel", StringComparison.Ordinal)
                         && !string.Equals(s.Name, "gateway", StringComparison.Ordinal))
                     .OrderBy(s => s.Port))
        {
            yield return service;
        }

        if (plan.Services.TryGetValue("gateway", out LocalDevServiceSpec? gateway))
        {
            yield return gateway;
        }
    }

    private static async Task<string> StartContainerAsync(
        LocalDevContainerSpec container,
        string repoRoot,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        string runtimeName = $"cadence-dev-{container.Name}-{Guid.NewGuid().ToString("N")[..8]}";
        var args = new List<string>
        {
            "run",
            "--detach",
            "--rm",
            "--name",
            runtimeName,
        };

        foreach (var (hostPort, containerPort) in container.Ports)
        {
            args.Add("-p");
            args.Add($"127.0.0.1:{hostPort.ToString(CultureInfo.InvariantCulture)}:{containerPort.ToString(CultureInfo.InvariantCulture)}");
        }

        foreach (var (key, value) in container.Environment)
        {
            args.Add("-e");
            args.Add($"{key}={value}");
        }

        foreach (string mount in container.BindMounts)
        {
            args.Add("-v");
            args.Add(mount);
        }

        args.Add("--");
        args.Add(container.Image);
        args.AddRange(container.CommandArgs);

        await output.WriteLineAsync($"[dev] Starting container '{container.Name}' ({container.Image})...").ConfigureAwait(false);
        if (!ProcessPrimitives.TryRunCaptured("docker", repoRoot, args, out ProcessOutput runOutput, timeoutMilliseconds: 120_000)
            || runOutput.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Failed to start Docker container '{container.Name}' (exit {runOutput.ExitCode.ToString(CultureInfo.InvariantCulture)}): {runOutput.Stderr}".Trim());
        }

        cancellationToken.ThrowIfCancellationRequested();
        return runtimeName;
    }

    private static async Task WaitForContainerAsync(
        LocalDevContainerSpec container,
        string runtimeName,
        HttpClient httpClient,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromMinutes(3))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.Equals(container.Name, "postgres", StringComparison.Ordinal))
            {
                string pw = container.Environment["POSTGRES_PASSWORD"];
                string user = container.Environment["POSTGRES_USER"];
                string db = container.Environment["POSTGRES_DB"];
                if (ProcessPrimitives.TryRunCaptured(
                        "docker",
                        workingDirectory: null,
                        [
                            "exec",
                            "-e",
                            $"PGPASSWORD={pw}",
                            runtimeName,
                            "psql",
                            "-h",
                            "127.0.0.1",
                            "-p",
                            "5432",
                            "-U",
                            user,
                            "-d",
                            db,
                            "-tAc",
                            "SELECT 1",
                        ],
                        out ProcessOutput pgOut,
                        timeoutMilliseconds: 5_000)
                    && pgOut.ExitCode == 0
                    && string.Equals(pgOut.Stdout.Trim(), "1", StringComparison.Ordinal))
                {
                    await output.WriteLineAsync($"[dev] Container '{container.Name}' is ready.").ConfigureAwait(false);
                    return;
                }
            }
            else if (container.ReadinessUrl is not null)
            {
                if (await ProbeUrlAsync(httpClient, container.ReadinessUrl, cancellationToken).ConfigureAwait(false))
                {
                    await output.WriteLineAsync($"[dev] Container '{container.Name}' is ready ({container.ReadinessUrl}).").ConfigureAwait(false);
                    return;
                }
            }
            else if (container.Ports.Count > 0 && await ProbeTcpPortAsync(container.Ports[0].HostPort, cancellationToken).ConfigureAwait(false))
            {
                await output.WriteLineAsync($"[dev] Container '{container.Name}' is accepting connections.").ConfigureAwait(false);
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Timed out waiting for container '{container.Name}' to become ready.");
    }

    private static readonly Lock OutputSyncLock = new();

    private static Process StartManagedProcess(string name, ProcessStartInfo psi, TextWriter output)
    {
        Process? process = PosixProcessLauncher.Start(psi);
        if (process is null)
        {
            throw new InvalidOperationException($"Failed to start process for '{name}' ({psi.FileName}).");
        }

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (OutputSyncLock)
                {
                    output.WriteLine($"[{name}] {e.Data}");
                }
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (OutputSyncLock)
                {
                    output.WriteLine($"[{name}] {e.Data}");
                }
            }
        };

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static async Task WaitForHttpEndpointAsync(
        string name,
        string url,
        Process process,
        HttpClient httpClient,
        TextWriter output,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited)
            {
                throw new InvalidOperationException(
                    $"Service '{name}' exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)} before '{url}' became ready.");
            }

            if (await ProbeUrlAsync(httpClient, url, cancellationToken).ConfigureAwait(false))
            {
                await output.WriteLineAsync($"[dev] '{name}' ready at {url}.").ConfigureAwait(false);
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Timed out after {timeout.TotalSeconds:F0}s waiting for '{name}' at {url}.");
    }

    private static async Task<bool> ProbeUrlAsync(HttpClient httpClient, string url, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            return (int)response.StatusCode is >= 200 and < 400;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task<bool> ProbeTcpPortAsync(int port, CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static async Task ShutdownAsync(
        IReadOnlyList<(string Name, Process Process)> processes,
        IReadOnlyList<string> containers,
        TextWriter output)
    {
        for (int i = processes.Count - 1; i >= 0; i--)
        {
            var (_, process) = processes[i];
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // Best-effort process cleanup on shutdown.
            }
            finally
            {
                process.Dispose();
            }
        }

        for (int i = containers.Count - 1; i >= 0; i--)
        {
            string containerName = containers[i];
            ProcessPrimitives.TryRunCaptured("docker", workingDirectory: null, ["rm", "--force", "--volumes", containerName], out _, timeoutMilliseconds: 30_000);
        }

        if (processes.Count > 0 || containers.Count > 0)
        {
            await output.WriteLineAsync("[dev] Stopped local stack.").ConfigureAwait(false);
        }
    }
}
