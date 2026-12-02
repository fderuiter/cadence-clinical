using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Testing.Persistence;

/// <summary>
/// Ephemeral PostgreSQL container driven directly through the <c>docker</c> CLI over <see cref="PostgresTestImage.Image"/>,
/// replacing <c>Testcontainers.PostgreSql</c> across integration and end-to-end database fixtures.
/// </summary>
public sealed class DockerPostgresContainer : IAsyncDisposable
{
    /// <summary>Default database superuser created by the official PostgreSQL image.</summary>
    public const string DefaultUsername = "postgres";

    /// <summary>Default database created by the official PostgreSQL image.</summary>
    public const string DefaultDatabase = "postgres";

    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ReadinessPollDelay = TimeSpan.FromMilliseconds(200);

    private readonly string _containerId;
    private readonly string _connectionString;
    private int _disposed;

    private DockerPostgresContainer(string containerId, int hostPort, string connectionString)
    {
        _containerId = containerId;
        HostPort = hostPort;
        _connectionString = connectionString;
    }

    /// <summary>Ephemeral host loopback port mapped to container port <c>5432</c>.</summary>
    public int HostPort { get; }

    /// <summary>Returns an Npgsql superuser connection string preserving credentials across secondary connection builders.</summary>
    public string GetConnectionString() => _connectionString;

    /// <summary>Builds the <c>docker run</c> argument list for an ephemeral loopback-bound PostgreSQL container.</summary>
    public static IReadOnlyList<string> BuildRunArguments(string containerName, string password, string? image = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        return
        [
            "run",
            "--detach",
            "--rm",
            "--name",
            containerName,
            "--publish",
            "127.0.0.1::5432",
            "--env",
            $"POSTGRES_USER={DefaultUsername}",
            "--env",
            $"POSTGRES_PASSWORD={password}",
            "--env",
            $"POSTGRES_DB={DefaultDatabase}",
            string.IsNullOrWhiteSpace(image) ? PostgresTestImage.Image : image,
        ];
    }

    /// <summary>Parses the mapped host TCP port from <c>docker port &lt;container&gt; 5432/tcp</c> output.</summary>
    public static int ParsePublishedHostPort(string dockerPortOutput)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dockerPortOutput);

        foreach (string rawLine in dockerPortOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = rawLine.LastIndexOf(':');
            if (colon >= 0 &&
                int.TryParse(rawLine[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int port) &&
                port is > 0 and <= 65535)
            {
                return port;
            }
        }

        throw new InvalidOperationException($"Unable to parse published PostgreSQL host port from docker port output: '{dockerPortOutput.Trim()}'.");
    }

    /// <summary>Formats the loopback superuser connection string with <c>Persist Security Info=true</c> for PostgreSQL 18 SCRAM.</summary>
    public static string FormatConnectionString(int hostPort, string password)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(hostPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hostPort, 65535);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        return $"Host=127.0.0.1;Port={hostPort.ToString(CultureInfo.InvariantCulture)};Database={DefaultDatabase};Username={DefaultUsername};Password={password};Persist Security Info=true";
    }

    /// <summary>Starts an ephemeral <see cref="PostgresTestImage.Image"/> container and waits until TCP SQL connections succeed.</summary>
    public static async Task<DockerPostgresContainer> StartAsync(CancellationToken cancellationToken = default)
    {
        string containerName = $"cadence-pg-test-{Guid.NewGuid():N}";
        string password = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

        using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startupCts.CancelAfter(StartupTimeout);

        var (runExit, runStdout, runStderr) = await RunDockerAsync(
            BuildRunArguments(containerName, password),
            startupCts.Token).ConfigureAwait(false);
        if (runExit != 0 || string.IsNullOrWhiteSpace(runStdout))
        {
            throw new InvalidOperationException(
                $"Failed to start PostgreSQL container '{PostgresTestImage.Image}' (exit {runExit.ToString(CultureInfo.InvariantCulture)}): {FirstNonEmpty(runStderr, runStdout)}");
        }

        string containerId = runStdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
        try
        {
            var (portExit, portStdout, portStderr) = await RunDockerAsync(
                ["port", containerId, "5432/tcp"],
                startupCts.Token).ConfigureAwait(false);
            if (portExit != 0)
            {
                throw new InvalidOperationException(
                    $"Failed to query published port for PostgreSQL container '{containerId}': {FirstNonEmpty(portStderr, portStdout)}");
            }

            int hostPort = ParsePublishedHostPort(portStdout);
            await WaitUntilReadyAsync(containerId, hostPort, password, startupCts.Token).ConfigureAwait(false);
            return new DockerPostgresContainer(containerId, hostPort, FormatConnectionString(hostPort, password));
        }
        catch (Exception ex)
        {
            string logs = await TryReadContainerLogsAsync(containerId).ConfigureAwait(false);
            await RemoveContainerAsync(containerId).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(logs))
            {
                throw;
            }

            throw new InvalidOperationException($"{ex.Message} Container logs: {logs}", ex);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await RemoveContainerAsync(_containerId).ConfigureAwait(false);
    }

    private static async Task WaitUntilReadyAsync(
        string containerId,
        int hostPort,
        string password,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        string lastError = "PostgreSQL did not accept TCP queries yet.";

        while (!cancellationToken.IsCancellationRequested)
        {
            var (probeExit, probeOut, probeErr) = await RunDockerAsync(
                [
                    "exec",
                    "--env",
                    $"PGPASSWORD={password}",
                    containerId,
                    "psql",
                    "-h",
                    "127.0.0.1",
                    "-p",
                    "5432",
                    "-U",
                    DefaultUsername,
                    "-d",
                    DefaultDatabase,
                    "-tAc",
                    "SELECT 1",
                ],
                cancellationToken).ConfigureAwait(false);

            if (probeExit == 0 && probeOut.Trim() == "1" && await CanOpenHostTcpAsync(hostPort, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            lastError = FirstNonEmpty(probeErr, probeOut);
            await Task.Delay(ReadinessPollDelay, cancellationToken).ConfigureAwait(false);
        }

        throw new InvalidOperationException(
            $"Timed out after {stopwatch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)}s waiting for PostgreSQL container '{containerId}' on 127.0.0.1:{hostPort.ToString(CultureInfo.InvariantCulture)}: {lastError}");
    }

    private static async Task<bool> CanOpenHostTcpAsync(int hostPort, CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", hostPort, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static async Task<string> TryReadContainerLogsAsync(string containerId)
    {
        try
        {
            using var cts = new CancellationTokenSource(CommandTimeout);
            var (_, stdout, stderr) = await RunDockerAsync(["logs", "--tail", "40", containerId], cts.Token).ConfigureAwait(false);
            return FirstNonEmpty(stderr, stdout);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private static async Task RemoveContainerAsync(string containerId)
    {
        try
        {
            using var cts = new CancellationTokenSource(CommandTimeout);
            await RunDockerAsync(["rm", "--force", "--volumes", containerId], cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException)
        {
            // Best-effort container cleanup during test teardown.
        }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunDockerAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        ConfigureRootlessSocketIfNeeded(psi);

        Process process;
        try
        {
            process = Process.Start(psi)
                ?? throw new InvalidOperationException("Process.Start returned null for 'docker'.");
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException(
                "Unable to launch 'docker' CLI required by CADENCE_TEST_DOCKER=1. Ensure Docker Engine is installed and on PATH.",
                ex);
        }

        using (process)
        {
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKillProcess(process);
                throw;
            }

            string stdout = await stdoutTask.ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);
            return (process.ExitCode, stdout, stderr);
        }
    }

    private static void ConfigureRootlessSocketIfNeeded(ProcessStartInfo psi)
    {
        if (OperatingSystem.IsWindows() || File.Exists("/var/run/docker.sock"))
        {
            return;
        }

        IDictionary env = Environment.GetEnvironmentVariables();
        foreach (DictionaryEntry entry in env)
        {
            if (entry.Key is string key &&
                string.Equals(key, "DOCKER_HOST", StringComparison.OrdinalIgnoreCase) &&
                entry.Value is string value &&
                !string.IsNullOrWhiteSpace(value))
            {
                return;
            }
        }

        string rootlessSocket = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".docker",
            "run",
            "docker.sock");
        if (File.Exists(rootlessSocket))
        {
            psi.Environment["DOCKER_HOST"] = $"unix://{rootlessSocket}";
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Process exited concurrently.
        }
    }

    private static string FirstNonEmpty(string first, string second) =>
        !string.IsNullOrWhiteSpace(first) ? first.Trim() : second.Trim();
}
