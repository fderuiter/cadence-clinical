using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

using Cadence.ToolingCore.Services;

namespace Cadence.ToolingCore.Primitives;

public readonly record struct ProcessOutput(int ExitCode, string Stdout, string Stderr);

/// <summary>
/// Shared AOT-safe subprocess execution helpers built over <see cref="PosixProcessLauncher"/>.
/// </summary>
public static class ProcessPrimitives
{
    public static string? FindExecutableOnPath(string toolName, string? pathEnv)
    {
        if (string.IsNullOrEmpty(pathEnv))
        {
            return null;
        }

        string[] suffixes = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat", ""] : [""];
        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string suffix in suffixes)
            {
                string candidate = Path.Combine(dir, toolName + suffix);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    public static ProcessStartInfo CreateStartInfo(
        string fileName,
        string? workingDirectory = null,
        IEnumerable<string>? arguments = null,
        bool redirectInput = false,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectInput,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }

        if (redirectInput)
        {
            psi.StandardInputEncoding = WorkspacePrimitives.Utf8NoBom;
        }

        if (arguments is not null)
        {
            foreach (string arg in arguments)
            {
                psi.ArgumentList.Add(arg);
            }
        }

        if (environment is not null)
        {
            foreach (KeyValuePair<string, string?> entry in environment)
            {
                psi.Environment[entry.Key] = entry.Value;
            }
        }

        return psi;
    }

    public static Process? StartProcess(ProcessStartInfo startInfo)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        return PosixProcessLauncher.Start(startInfo);
    }

    public static ProcessOutput RunCaptured(
        ProcessStartInfo startInfo,
        string? standardInput = null,
        int? timeoutMilliseconds = null)
    {
        ArgumentNullException.ThrowIfNull(startInfo);

        using Process? proc = PosixProcessLauncher.Start(startInfo);
        if (proc is null)
        {
            return new ProcessOutput(-1, string.Empty, $"Failed to start process '{startInfo.FileName}'.");
        }

        Task<string> stdoutTask = startInfo.RedirectStandardOutput
            ? proc.StandardOutput.ReadToEndAsync()
            : Task.FromResult(string.Empty);
        Task<string> stderrTask = startInfo.RedirectStandardError
            ? proc.StandardError.ReadToEndAsync()
            : Task.FromResult(string.Empty);

        if (startInfo.RedirectStandardInput)
        {
            if (standardInput is not null)
            {
                proc.StandardInput.Write(standardInput);
            }

            proc.StandardInput.Close();
        }

        if (timeoutMilliseconds is int timeoutMs)
        {
            if (!proc.WaitForExit(timeoutMs))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Process exited between WaitForExit and Kill.
                }

                return new ProcessOutput(-1, string.Empty, $"Process '{startInfo.FileName}' timed out after {timeoutMs}ms.");
            }

            proc.WaitForExit();
        }
        else
        {
            proc.WaitForExit();
        }

        Task.WaitAll(stdoutTask, stderrTask);
        return new ProcessOutput(proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }

    public static async Task<ProcessOutput> RunCapturedAsync(
        ProcessStartInfo startInfo,
        System.Threading.CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(startInfo);

        using Process? proc = PosixProcessLauncher.Start(startInfo);
        if (proc is null)
        {
            return new ProcessOutput(-1, string.Empty, $"Failed to start process '{startInfo.FileName}'.");
        }

        Task<string> stdoutTask = startInfo.RedirectStandardOutput
            ? proc.StandardOutput.ReadToEndAsync(cancellationToken)
            : Task.FromResult(string.Empty);
        Task<string> stderrTask = startInfo.RedirectStandardError
            ? proc.StandardError.ReadToEndAsync(cancellationToken)
            : Task.FromResult(string.Empty);

        try
        {
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            throw;
        }

        string stdout = await stdoutTask.ConfigureAwait(false);
        string stderr = await stderrTask.ConfigureAwait(false);
        return new ProcessOutput(proc.ExitCode, stdout, stderr);
    }

    public static bool TryRunCaptured(
        string fileName,
        string? workingDirectory,
        IEnumerable<string> arguments,
        out ProcessOutput output,
        string? standardInput = null,
        int? timeoutMilliseconds = null)
    {
        try
        {
            var psi = CreateStartInfo(fileName, workingDirectory, arguments, redirectInput: standardInput is not null);
            output = RunCaptured(psi, standardInput, timeoutMilliseconds);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            output = new ProcessOutput(-1, string.Empty, ex.Message);
            return false;
        }
    }
}
