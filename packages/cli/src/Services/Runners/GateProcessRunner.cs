using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

using Cadence.ToolingCore.Primitives;

namespace Cadence.Cli.Services.Runners;

/// <summary>Shared process-execution helpers for quality gate runners.</summary>
public static class GateProcessRunner
{
    public static bool IsDotnetAvailable() =>
        ProcessPrimitives.FindExecutableOnPath("dotnet", Environment.GetEnvironmentVariable("PATH")) is not null;

    public static int RunQuietProcess(string workingDirectory, string fileName, params string[] arguments)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        ConfigureSingleShotDotnetProcess(psi, fileName);
        foreach (string argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                return 1;
            }

            var stderrTask = process.StandardError.ReadToEndAsync();
            _ = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            _ = stderrTask.GetAwaiter().GetResult();
            return process.ExitCode;
        }
        catch (Win32Exception ex)
        {
            Console.WriteLine($"[ERROR] Could not run {fileName}: {ex.Message}");
            return 1;
        }
    }

    public static int RunProcess(string workingDirectory, string fileName, params string[] arguments)
    {
        var psi = new ProcessStartInfo(fileName) { WorkingDirectory = workingDirectory, UseShellExecute = false };
        ConfigureSingleShotDotnetProcess(psi, fileName);
        foreach (string argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                return 1;
            }

            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception ex)
        {
            Console.WriteLine($"[ERROR] Could not run {fileName}: {ex.Message}");
            return 1;
        }
    }

    private static void ConfigureSingleShotDotnetProcess(ProcessStartInfo psi, string fileName)
    {
        if (string.Equals(Path.GetFileNameWithoutExtension(fileName), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
            psi.Environment["UseSharedCompilation"] = "false";
            psi.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
        }
    }
}
