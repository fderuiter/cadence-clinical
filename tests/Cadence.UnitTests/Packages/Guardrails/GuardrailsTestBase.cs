using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentMutationCollection
{
    public const string Name = "ProcessEnvironmentMutation";

    private ProcessEnvironmentMutationCollection()
    {
    }
}

public abstract class GuardrailsTestBase : IDisposable
{
    protected static readonly string PrivateKeyHeader = "-----BEGIN " + "PRIVATE KEY-----";
    protected readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cadence-guardrails-test-{Guid.NewGuid():N}");

    protected GuardrailsTestBase()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing || !Directory.Exists(_tempDir))
        {
            return;
        }

        foreach (var file in new DirectoryInfo(_tempDir).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.Attributes = FileAttributes.Normal;
        }

        Directory.Delete(_tempDir, recursive: true);
    }

    protected void RunDotnetInTemp(params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _tempDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.Environment["DOTNET_NOLOGO"] = "1";
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        psi.Environment["UseSharedCompilation"] = "false";
        psi.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        var stderrTask = process.StandardError.ReadToEndAsync();
        string stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        string stderr = stderrTask.GetAwaiter().GetResult();
        process.ExitCode.Should().Be(0, stdout + stderr);
    }

    protected void CreateCadenceBinLinterStubs()
    {
        string binDir = Path.Combine(_tempDir, ".cadence", "bin");
        Directory.CreateDirectory(binDir);

        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(
                Path.Combine(binDir, "actionlint.exe"),
                "stub");
            File.WriteAllText(
                Path.Combine(binDir, "hadolint.exe"),
                "stub");
            File.WriteAllText(
                Path.Combine(binDir, "shellcheck.exe"),
                "stub");
            return;
        }

        string actionlintPath = Path.Combine(binDir, "actionlint");
        File.WriteAllText(
            actionlintPath,
            "#!/bin/sh\n" +
            "if [ \"${1:-}\" = \"-version\" ]; then echo '1.7.12'; exit 0; fi\n" +
            "for f in \"$@\"; do\n" +
            "  if grep -q 'INVALID_WORKFLOW_MARKER' \"$f\" 2>/dev/null; then\n" +
            "    echo \"$f:1:1: invalid workflow marker\"\n" +
            "    exit 1\n" +
            "  fi\n" +
            "done\n" +
            "exit 0\n");
        File.SetUnixFileMode(actionlintPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string hadolintPath = Path.Combine(binDir, "hadolint");
        File.WriteAllText(
            hadolintPath,
            "#!/bin/sh\n" +
            "if [ \"${1:-}\" = \"--version\" ]; then echo 'Haskell Dockerfile Linter 2.15.1'; exit 0; fi\n" +
            "for f in \"$@\"; do\n" +
            "  if [ -f \"$f\" ] && grep -q 'INVALID_DOCKERFILE_MARKER' \"$f\" 2>/dev/null; then\n" +
            "    echo \"$f:2 DL3000 error: invalid dockerfile marker\"\n" +
            "    exit 1\n" +
            "  fi\n" +
            "done\n" +
            "exit 0\n");
        File.SetUnixFileMode(hadolintPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string shellcheckPath = Path.Combine(binDir, "shellcheck");
        File.WriteAllText(
            shellcheckPath,
            "#!/bin/sh\n" +
            "if [ \"${1:-}\" = \"--version\" ]; then echo 'ShellCheck - shell script analysis tool'; echo 'version: 0.11.0'; exit 0; fi\n" +
            "if [ \"${1:-}\" != \"-x\" ]; then echo 'missing -x flag'; exit 1; fi\n" +
            "shift\n" +
            "for f in \"$@\"; do\n" +
            "  if [ -f \"$f\" ] && grep -q 'INVALID_SHELL_MARKER' \"$f\" 2>/dev/null; then\n" +
            "    echo \"$f:2:1: error: invalid shell marker\"\n" +
            "    exit 1\n" +
            "  fi\n" +
            "  if [ \"$f\" = \".githooks/pre-commit\" ] && [ ! -f 'scripts/resolve_dotnet_env.sh' ]; then\n" +
            "    echo \"$f:2:1: warning: SC1091 sourced script missing from workspace\"\n" +
            "    exit 1\n" +
            "  fi\n" +
            "done\n" +
            "exit 0\n");
        File.SetUnixFileMode(shellcheckPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    protected (int ExitCode, string Stderr) RunHook(
        string hookPath,
        string pathEnv,
        string homeDir,
        IReadOnlyDictionary<string, string?>? extraEnv = null)
    {
        var psi = new ProcessStartInfo("/bin/sh")
        {
            WorkingDirectory = _tempDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add(hookPath);
        psi.Environment["PATH"] = pathEnv;
        psi.Environment["HOME"] = homeDir;
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        psi.Environment["UseSharedCompilation"] = "false";
        psi.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
        psi.Environment.Remove("DOTNET_ROOT");
        psi.Environment.Remove("LOCALAPPDATA");
        psi.Environment.Remove("USERPROFILE");
        if (extraEnv is not null)
        {
            foreach (var (key, value) in extraEnv)
            {
                psi.Environment[key] = value;
            }
        }

        using var process = Process.Start(psi)!;
        var stderrTask = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        string stderr = stderrTask.GetAwaiter().GetResult();
        return (process.ExitCode, stderr);
    }

    protected (int ExitCode, string Stdout, string Stderr) RunNodeCli(
        string runCliScriptPath,
        string[] cliArgs,
        string pathEnv,
        string homeDir,
        IReadOnlyDictionary<string, string?>? extraEnv = null)
    {
        string nodeExe = PosixProcessLauncher.ResolveExecutablePath("node")!;
        var psi = new ProcessStartInfo(nodeExe)
        {
            WorkingDirectory = _tempDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add(runCliScriptPath);
        foreach (string arg in cliArgs)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["PATH"] = pathEnv;
        psi.Environment["HOME"] = homeDir;
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        psi.Environment["UseSharedCompilation"] = "false";
        psi.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
        psi.Environment.Remove("DOTNET_ROOT");
        psi.Environment.Remove("LOCALAPPDATA");
        psi.Environment.Remove("USERPROFILE");
        psi.Environment.Remove("GITHUB_ACTIONS");
        psi.Environment.Remove("CADENCE_CLI_CACHE_HIT");
        if (extraEnv is not null)
        {
            foreach (var (key, value) in extraEnv)
            {
                psi.Environment[key] = value;
            }
        }

        using var process = Process.Start(psi)!;
        var stderrTask = process.StandardError.ReadToEndAsync();
        string stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        string stderr = stderrTask.GetAwaiter().GetResult();
        return (process.ExitCode, stdout, stderr);
    }

    protected static (int ExitCode, string CombinedOutput) RunProcessCapture(ProcessStartInfo psi)
    {
        using var proc = Process.Start(psi)!;
        var stderrTask = proc.StandardError.ReadToEndAsync();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        string stderr = stderrTask.GetAwaiter().GetResult();
        return (proc.ExitCode, stdout + stderr);
    }

    protected static void WriteExecutable(string path, string content)
    {
        File.WriteAllText(path, content);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    protected string Write(string relativePath, string content)
    {
        string fullPath = Path.Combine(_tempDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
        return fullPath;
    }

    protected void InitGitRepo()
    {
        RunGit("init", "-q", "-b", "main");
        RunGit("config", "user.email", "test@example.invalid");
        RunGit("config", "user.name", "Test");
    }

    protected void RunGit(params string[] args) => _ = CaptureGit(args);

    protected string CaptureGit(params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = _tempDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        string output = process.StandardOutput.ReadToEnd();
        string err = process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, err);
        return output;
    }

    protected static Dictionary<(string Path, string Attribute), string> CheckGitAttributes(
        string repoRoot,
        IReadOnlyList<string> attributes,
        IReadOnlyList<string> paths)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("check-attr");
        psi.ArgumentList.Add("-z");
        foreach (string attr in attributes)
        {
            psi.ArgumentList.Add(attr);
        }

        psi.ArgumentList.Add("--");
        foreach (string path in paths)
        {
            psi.ArgumentList.Add(path);
        }

        using var process = Process.Start(psi)!;
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, stderr);

        string[] fields = stdout.Split('\0', StringSplitOptions.None);
        var results = new Dictionary<(string Path, string Attribute), string>();
        for (int i = 0; i + 2 < fields.Length; i += 3)
        {
            results[(fields[i], fields[i + 1])] = fields[i + 2];
        }

        return results;
    }

    protected static (int ExitCode, string CombinedOutput) RunWizardWithCustomPath(
        string wizardPath,
        string pathEnv,
        string cadenceBinDir,
        string actionlintUrl,
        string actionlintSha,
        string hadolintUrl,
        string hadolintSha)
    {
        var psi = new ProcessStartInfo("/bin/bash")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add(wizardPath);
        psi.ArgumentList.Add("--linters-only");
        psi.Environment["PATH"] = pathEnv;
        psi.Environment["CADENCE_BIN_DIR"] = cadenceBinDir;
        psi.Environment["ACTIONLINT_DOWNLOAD_URL"] = actionlintUrl;
        psi.Environment["ACTIONLINT_SHA256"] = actionlintSha;
        psi.Environment["HADOLINT_DOWNLOAD_URL"] = hadolintUrl;
        psi.Environment["HADOLINT_SHA256"] = hadolintSha;
        psi.Environment.Remove("GITHUB_ACTIONS");
        psi.Environment.Remove("CADENCE_CLI_AOT");
        psi.Environment.Remove("CADENCE_CLI_CACHE_HIT");

        return RunProcessCapture(psi);
    }

    protected static string? ResolveFromSystemPath(string binaryName)
    {
        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string entry in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(entry, binaryName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    protected static (int ExitCode, string CombinedOutput) RunWizardLintersOnly(
        string wizardPath,
        string cadenceBinDir,
        string actionlintUrl,
        string actionlintSha,
        string hadolintUrl,
        string hadolintSha,
        string shellcheckUrl,
        string shellcheckSha,
        string? customPath = null)
    {
        var psi = new ProcessStartInfo("/bin/bash")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add(wizardPath);
        psi.ArgumentList.Add("--linters-only");
        if (customPath is not null)
        {
            psi.Environment["PATH"] = customPath;
        }

        psi.Environment["CADENCE_BIN_DIR"] = cadenceBinDir;
        psi.Environment["ACTIONLINT_DOWNLOAD_URL"] = actionlintUrl;
        psi.Environment["ACTIONLINT_SHA256"] = actionlintSha;
        psi.Environment["HADOLINT_DOWNLOAD_URL"] = hadolintUrl;
        psi.Environment["HADOLINT_SHA256"] = hadolintSha;
        psi.Environment["SHELLCHECK_DOWNLOAD_URL"] = shellcheckUrl;
        psi.Environment["SHELLCHECK_SHA256"] = shellcheckSha;
        psi.Environment.Remove("GITHUB_ACTIONS");
        psi.Environment.Remove("CADENCE_CLI_AOT");
        psi.Environment.Remove("CADENCE_CLI_CACHE_HIT");

        return RunProcessCapture(psi);
    }
}
