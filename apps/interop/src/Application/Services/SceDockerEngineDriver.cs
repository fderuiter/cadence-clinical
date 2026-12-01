using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Apps.Interop.Application.Services;

public record SandboxExecutionRequest(
    string Language,
    string SourceCode,
    string LockfileContent,
    string LockType,
    int MaxMemoryMb = SceDockerEngineDriver.DefaultMemoryMb,
    int TimeoutSeconds = SceDockerEngineDriver.DefaultTimeoutSeconds,
    bool NetworkIsolated = true,
    bool FilesystemReadonlyRoot = true,
    string? ContainerImageOverride = null,
    Dictionary<string, string>? EnvironmentVariables = null,
    long MaxOutputBytes = SceDockerEngineDriver.DefaultMaxOutputBytes
);

public record GeneratedArtifactDto(
    string ArtifactId,
    string Name,
    string ArtifactType,
    string FilePath,
    string MimeType,
    long SizeBytes,
    string Sha256Digest,
    string? ContentPreview
);

public record SandboxExecutionResult(
    int ExitCode,
    string Stdout,
    string Stderr,
    long DurationMs,
    string ContainerImageDigest,
    List<GeneratedArtifactDto> Artifacts,
    string OutputArtifactsDigest
);

public interface ISceDockerEngineDriver
{
    Task<SandboxExecutionResult> ExecuteInSandboxAsync(SandboxExecutionRequest request, CancellationToken ct = default);
}

public partial class SceDockerEngineDriver : ISceDockerEngineDriver
{
    public const string DefaultPlaceholderImageDigest = "sha256:cadence-sce-r4.4-py3.14-validated-base-2026";
    public const string DefaultPythonImage = "cadence-sce-py:latest";
    public const string DefaultRImage = "cadence-sce-r:latest";

    public const int MinMemoryMb = 256;
    public const int DefaultMemoryMb = 2048;
    public const int MaxMemoryMbLimit = 8192;

    public const int MinTimeoutSeconds = 1;
    public const int DefaultTimeoutSeconds = 300;
    public const int MaxTimeoutSecondsLimit = 3600;

    public const long DefaultMaxOutputBytes = 10L * 1024 * 1024;
    public const long MaxOutputBytesLimit = 10L * 1024 * 1024;

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> ApprovedImagesByLanguage =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["PYTHON"] = new HashSet<string>(StringComparer.Ordinal)
            {
                DefaultPythonImage,
            },
            ["R"] = new HashSet<string>(StringComparer.Ordinal)
            {
                DefaultRImage,
            },
        };

    internal static int ClampMemoryMb(int memoryMb) =>
        Math.Clamp(memoryMb, MinMemoryMb, MaxMemoryMbLimit);

    internal static int ClampTimeoutSeconds(int timeoutSeconds) =>
        Math.Clamp(timeoutSeconds, MinTimeoutSeconds, MaxTimeoutSecondsLimit);

    internal static long ClampMaxOutputBytes(long maxOutputBytes) =>
        maxOutputBytes <= 0
            ? DefaultMaxOutputBytes
            : Math.Min(maxOutputBytes, MaxOutputBytesLimit);

    internal static bool TryResolveApprovedImage(
        string? language,
        string? requestedImage,
        out string resolvedImage,
        out string error)
    {
        if (string.IsNullOrWhiteSpace(language)
            || !ApprovedImagesByLanguage.TryGetValue(language, out var allowedImages))
        {
            resolvedImage = string.Empty;
            error = $"Unsupported statistical computing language '{language}'.";
            return false;
        }

        string defaultImage = language.Equals("R", StringComparison.OrdinalIgnoreCase)
            ? DefaultRImage
            : DefaultPythonImage;

        if (string.IsNullOrWhiteSpace(requestedImage)
            || string.Equals(requestedImage, DefaultPlaceholderImageDigest, StringComparison.Ordinal))
        {
            resolvedImage = defaultImage;
            error = string.Empty;
            return true;
        }

        if (requestedImage.StartsWith('-') || !allowedImages.Contains(requestedImage))
        {
            resolvedImage = string.Empty;
            error = $"Container image '{requestedImage}' is not in the approved SCE allow-list for language '{language.ToUpperInvariant()}'.";
            return false;
        }

        resolvedImage = requestedImage;
        error = string.Empty;
        return true;
    }

    internal static IReadOnlyList<string> BuildDockerArguments(
        SandboxExecutionRequest request,
        string tempDir,
        string imageName)
    {
        int clampedMemoryMb = ClampMemoryMb(request.MaxMemoryMb);
        string cmdRunner = request.Language.Equals("R", StringComparison.OrdinalIgnoreCase)
            ? "Rscript /workspace/script.R"
            : "python /workspace/script.py";

        var args = new List<string>
        {
            "run",
            "--rm",
            "--network=none",
            "--read-only",
            "--cap-drop=ALL",
            "--security-opt=no-new-privileges",
            "--tmpfs",
            "/tmp:rw,noexec,nosuid,size=64m",
            "--memory",
            $"{clampedMemoryMb}m",
            "-v",
            $"{tempDir}:/workspace:rw",
            "-w",
            "/workspace",
        };

        if (request.EnvironmentVariables != null)
        {
            foreach (var (k, v) in request.EnvironmentVariables)
            {
                if (IsValidEnvironmentVariableName(k))
                {
                    args.Add("-e");
                    args.Add($"{k}={v}");
                }
            }
        }

        args.Add("--");
        args.Add(imageName);
        args.Add("sh");
        args.Add("-c");
        args.Add(cmdRunner);

        return args;
    }

    public async Task<SandboxExecutionResult> ExecuteInSandboxAsync(SandboxExecutionRequest request, CancellationToken ct = default)
    {
        if (!TryResolveApprovedImage(request.Language, request.ContainerImageOverride, out string imageName, out string imageError))
        {
            return CreateFailureResult(imageError, exitCode: 126);
        }

        var stopwatch = Stopwatch.StartNew();
        string tempDir = Path.Combine(Path.GetTempPath(), "cadence_sce_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            string ext = request.Language.Equals("R", StringComparison.OrdinalIgnoreCase) ? "R" : "py";
            string scriptPath = Path.Combine(tempDir, $"script.{ext}");
            await File.WriteAllTextAsync(scriptPath, request.SourceCode, ct);

            var dockerResult = await ExecuteDockerContainerAsync(request, tempDir, imageName, ct);
            stopwatch.Stop();

            return dockerResult with { DurationMs = stopwatch.ElapsedMilliseconds };
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
            catch
            {
                // Ignore cleanup error
            }
        }
    }

    private static async Task<SandboxExecutionResult> ExecuteDockerContainerAsync(
        SandboxExecutionRequest request,
        string tempDir,
        string imageName,
        CancellationToken ct)
    {
        try
        {
            int timeoutSeconds = ClampTimeoutSeconds(request.TimeoutSeconds);
            long maxOutputBytes = ClampMaxOutputBytes(request.MaxOutputBytes);

            var psi = new ProcessStartInfo
            {
                FileName = "docker",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            foreach (string arg in BuildDockerArguments(request, tempDir, imageName))
            {
                psi.ArgumentList.Add(arg);
            }

            using var process = new Process { StartInfo = psi };
            var stdoutBuilder = new StringBuilder();
            var stderrBuilder = new StringBuilder();

            process.OutputDataReceived += (_, e) => AppendBoundedLine(stdoutBuilder, e.Data, maxOutputBytes);
            process.ErrorDataReceived += (_, e) => AppendBoundedLine(stderrBuilder, e.Data, maxOutputBytes);

            if (!process.Start())
            {
                return CreateFailureResult("Failed to start docker process.", 127);
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            await process.WaitForExitAsync(cts.Token);

            string stdout = stdoutBuilder.ToString();
            string stderr = stderrBuilder.ToString();

            if (process.ExitCode == 125 || process.ExitCode == 127 || stdout.Contains("Unable to find image", StringComparison.Ordinal) || stderr.Contains("Unable to find image", StringComparison.Ordinal))
            {
                string errorMsg;
                if (!string.IsNullOrWhiteSpace(stderr))
                {
                    errorMsg = stderr.Trim();
                }
                else if (!string.IsNullOrWhiteSpace(stdout))
                {
                    errorMsg = stdout.Trim();
                }
                else
                {
                    errorMsg = $"Docker container execution failed with exit code {process.ExitCode}.";
                }

                int failureExitCode = process.ExitCode != 0 ? process.ExitCode : 127;
                return CreateFailureResult($"Container runtime execution failed: {errorMsg}", failureExitCode);
            }

            var artifacts = CollectArtifacts(tempDir, maxOutputBytes);
            string artifactsDigest = ComputeArtifactsMerkleDigest(artifacts);
            string imageDigest = ComputeSha256("docker:" + imageName);

            return new SandboxExecutionResult(
                ExitCode: process.ExitCode,
                Stdout: stdout,
                Stderr: stderr,
                DurationMs: 0,
                ContainerImageDigest: imageDigest,
                Artifacts: artifacts,
                OutputArtifactsDigest: artifactsDigest
            );
        }
        catch (Exception ex)
        {
            return CreateFailureResult($"Container sandbox execution error: {ex.Message}", 1);
        }
    }

    private static SandboxExecutionResult CreateFailureResult(string errorMessage, int exitCode = 1)
    {
        var emptyArtifacts = new List<GeneratedArtifactDto>();
        return new SandboxExecutionResult(
            ExitCode: exitCode != 0 ? exitCode : 1,
            Stdout: string.Empty,
            Stderr: errorMessage,
            DurationMs: 0,
            ContainerImageDigest: "sha256:0000000000000000000000000000000000000000000000000000000000000000",
            Artifacts: emptyArtifacts,
            OutputArtifactsDigest: ComputeArtifactsMerkleDigest(emptyArtifacts)
        );
    }
}
