using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Testing.Persistence;

/// <summary>
/// Ephemeral PostgreSQL Docker container helper for integration and end-to-end test fixtures.
/// Wraps the <c>docker</c> CLI directly with argument lists (modeled on <c>SceDockerEngineDriver</c>) and runs the
/// qualified <see cref="PostgresTestImage.Image"/> digest without external container orchestration SDKs.
/// </summary>
public sealed class DockerPostgresContainer : IAsyncDisposable
{
    private const string DockerHostKey = "DOCKER_HOST";
    private int _disposed;

    public DockerPostgresContainer(
        string image = PostgresTestImage.Image,
        string username = "postgres",
        string database = "postgres")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(database);

        if (image.StartsWith('-'))
        {
            throw new ArgumentException($"Container image '{image}' must not start with '-'.", nameof(image));
        }

        Image = image;
        Username = username;
        Database = database;
        Password = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        ContainerName = $"cadence-pg-{Guid.NewGuid():N}";
    }

    public string Image { get; }

    public string ContainerName { get; }

    public string? ContainerId { get; private set; }

    public const string LoopbackHost = "127.0.0.1";

    public int Port { get; private set; }

    public string Database { get; }

    public string Username { get; }

    public string Password { get; }

    public string ConnectionString =>
        Port > 0
            ? $"Host={LoopbackHost};Port={Port.ToString(CultureInfo.InvariantCulture)};Database={Database};Username={Username};Password={Password}"
            : throw new InvalidOperationException("PostgreSQL container has not been started yet.");

    public string GetConnectionString() => ConnectionString;

    internal static IReadOnlyList<string> BuildRunArguments(
        string containerName,
        string image,
        string username,
        string password,
        string database)
    {
        return
        [
            "run",
            "--detach",
            "--rm",
            "--name",
            containerName,
            "-e",
            $"POSTGRES_USER={username}",
            "-e",
            $"POSTGRES_PASSWORD={password}",
            "-e",
            $"POSTGRES_DB={database}",
            "-p",
            "127.0.0.1::5432",
            "--",
            image,
        ];
    }

    public static async Task<DockerPostgresContainer> StartNewAsync(
        string image = PostgresTestImage.Image,
        string username = "postgres",
        string database = "postgres",
        CancellationToken cancellationToken = default)
    {
        var container = new DockerPostgresContainer(image, username, database);
        try
        {
            await container.StartAsync(cancellationToken).ConfigureAwait(false);
            return container;
        }
        catch
        {
            await container.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        if (ContainerId is not null)
        {
            throw new InvalidOperationException($"Container '{ContainerName}' has already been started.");
        }

        using var fallbackCts = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : new CancellationTokenSource(TimeSpan.FromMinutes(2));
        CancellationToken token = fallbackCts.Token;

        var runArgs = BuildRunArguments(ContainerName, Image, Username, Password, Database);
        var runResult = await RunDockerAsync(runArgs, token).ConfigureAwait(false);
        if (runResult.ExitCode != 0 || string.IsNullOrWhiteSpace(runResult.StdOut))
        {
            throw new InvalidOperationException(
                $"Failed to start PostgreSQL container '{ContainerName}' from image '{Image}' (exit {runResult.ExitCode}): {runResult.StdErr}".Trim());
        }

        ContainerId = runResult.StdOut.Trim();

        try
        {
            Port = await ResolveHostPortAsync(ContainerId, token).ConfigureAwait(false);
            await WaitUntilReadyAsync(ContainerId, Port, token).ConfigureAwait(false);
        }
        catch
        {
            await RemoveContainerAsync(ContainerId).ConfigureAwait(false);
            ContainerId = null;
            Port = 0;
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        string? containerId = ContainerId ?? ContainerName;
        ContainerId = null;
        Port = 0;
        await RemoveContainerAsync(containerId).ConfigureAwait(false);
    }

    private static async Task<int> ResolveHostPortAsync(string containerId, CancellationToken cancellationToken)
    {
        var portResult = await RunDockerAsync(["port", containerId, "5432/tcp"], cancellationToken).ConfigureAwait(false);
        if (portResult.ExitCode != 0 || string.IsNullOrWhiteSpace(portResult.StdOut))
        {
            throw new InvalidOperationException(
                $"Failed to query mapped port for PostgreSQL container '{containerId}' (exit {portResult.ExitCode}): {portResult.StdErr}".Trim());
        }

        foreach (string rawLine in portResult.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = rawLine.LastIndexOf(':');
            if (colon >= 0 && int.TryParse(rawLine[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port > 0)
            {
                return port;
            }
        }

        throw new InvalidOperationException($"Could not parse mapped TCP port from 'docker port' output: '{portResult.StdOut.Trim()}'.");
    }

    private async Task WaitUntilReadyAsync(string containerId, int hostPort, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        string lastDiagnostic = "waiting for PostgreSQL startup";

        while (!cancellationToken.IsCancellationRequested)
        {
            var inspect = await RunDockerAsync(["inspect", "-f", "{{.State.Running}}", containerId], cancellationToken).ConfigureAwait(false);
            if (inspect.ExitCode != 0 || string.Equals(inspect.StdOut.Trim(), "false", StringComparison.OrdinalIgnoreCase))
            {
                var logs = await RunDockerAsync(["logs", "--tail", "50", containerId], CancellationToken.None).ConfigureAwait(false);
                throw new InvalidOperationException(
                    $"PostgreSQL container '{containerId}' exited before becoming ready. Logs:\n{logs.StdOut}\n{logs.StdErr}".Trim());
            }

            var probe = await RunDockerAsync(
                [
                    "exec",
                    "-e",
                    $"PGPASSWORD={Password}",
                    containerId,
                    "psql",
                    "-h",
                    "127.0.0.1",
                    "-p",
                    "5432",
                    "-U",
                    Username,
                    "-d",
                    Database,
                    "-v",
                    "ON_ERROR_STOP=1",
                    "-tAc",
                    "SELECT 1",
                ],
                cancellationToken).ConfigureAwait(false);

            if (probe.ExitCode == 0 && string.Equals(probe.StdOut.Trim(), "1", StringComparison.Ordinal))
            {
                try
                {
                    using var tcpClient = new TcpClient();
                    await tcpClient.ConnectAsync(IPAddress.Loopback, hostPort, cancellationToken).ConfigureAwait(false);
                    return;
                }
                catch (SocketException ex)
                {
                    lastDiagnostic = ex.Message;
                }
            }
            else
            {
                lastDiagnostic = string.IsNullOrWhiteSpace(probe.StdErr) ? probe.StdOut.Trim() : probe.StdErr.Trim();
            }

            if (stopwatch.Elapsed > TimeSpan.FromMinutes(2))
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(150), cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException(
            $"Timed out after {stopwatch.Elapsed.TotalSeconds:F1}s waiting for PostgreSQL container '{containerId}' on 127.0.0.1:{hostPort} ({lastDiagnostic}).");
    }

    private static async Task RemoveContainerAsync(string containerId)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await RunDockerAsync(["rm", "--force", "--volumes", containerId], cts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort cleanup during teardown.
        }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunDockerAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "docker",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (string arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        if ((!psi.Environment.TryGetValue(DockerHostKey, out string? configuredHost) || string.IsNullOrWhiteSpace(configuredHost))
            && !File.Exists("/var/run/docker.sock"))
        {
            string userSocket = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".docker", "run", "docker.sock");
            if (File.Exists(userSocket))
            {
                psi.Environment[DockerHostKey] = $"unix://{userSocket}";
            }
        }

        using var process = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var stdoutDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                stdoutDone.TrySetResult();
            }
            else
            {
                stdout.AppendLine(e.Data);
            }
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                stderrDone.TrySetResult();
            }
            else
            {
                stderr.AppendLine(e.Data);
            }
        };

        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the 'docker' CLI process.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await Task.WhenAll(stdoutDone.Task, stderrDone.Task).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore kill races on cancellation.
            }

            throw;
        }

        return (process.ExitCode, stdout.ToString(), stderr.ToString());
    }
}
