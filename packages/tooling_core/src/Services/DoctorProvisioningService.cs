using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// AOT-safe workspace provisioning backing <c>cadence doctor --auto-fix</c>.
/// Consolidates SHA-256 verified CLI linter downloads,
/// <c>dotnet tool restore</c>, <c>pnpm install --frozen-lockfile</c>, <c>.env</c> initialization,
/// and fail-closed Git pre-commit hook activation.
/// </summary>
public static partial class DoctorProvisioningService
{
    public const string CadenceBinDirEnvVar = "CADENCE_BIN_DIR";
    public const string ActionlintDownloadUrlEnvVar = "ACTIONLINT_DOWNLOAD_URL";
    public const string ActionlintSha256EnvVar = "ACTIONLINT_SHA256";
    public const string HadolintDownloadUrlEnvVar = "HADOLINT_DOWNLOAD_URL";
    public const string HadolintSha256EnvVar = "HADOLINT_SHA256";
    public const string ShellcheckDownloadUrlEnvVar = "SHELLCHECK_DOWNLOAD_URL";
    public const string ShellcheckSha256EnvVar = "SHELLCHECK_SHA256";

    public sealed record LinterPinDescriptor(
        string ToolName,
        string Version,
        string AssetName,
        string DefaultUrl,
        string PinnedSha256,
        string VersionFlag);

    private static readonly Dictionary<(ProvisioningPlatform Platform, Architecture Arch), (string ActionlintSha, string HadolintSha, string ShellcheckSha)> PinnedChecksums = new()
    {
        [(ProvisioningPlatform.Linux, Architecture.X64)] = (
            "8aca8db96f1b94770f1b0d72b6dddcb1ebb8123cb3712530b08cc387b349a3d8", // pragma: allowlist secret
            "f6b18723466c74b16396a3d9a7018a7822592978a7246ddb6f4e2de1357706b3", // pragma: allowlist secret
            "28827970d4166f58329182a0593f506ea54b40e34f18414ff43392baff9dc754"), // pragma: allowlist secret
        [(ProvisioningPlatform.Linux, Architecture.Arm64)] = (
            "325e971b6ba9bfa504672e29be93c24981eeb1c07576d730e9f7c8805afff0c6", // pragma: allowlist secret
            "10253e832d05a2a0abeae267260d2b046517b7e6249340f55672b6eb300f6ecf", // pragma: allowlist secret
            "ce1d8583a588c1065afc6808ee2d80746d463228323281e625300b3c5df35491"), // pragma: allowlist secret
        [(ProvisioningPlatform.MacOS, Architecture.X64)] = (
            "5b44c3bc2255115c9b69e30efc0fecdf498fdb63c5d58e17084fd5f16324c644", // pragma: allowlist secret
            "e72f0589bdc81a19cc83e4f5ca2f8c74be812fc6c158aacc04a3b56cfe944dc4", // pragma: allowlist secret
            "31b90f7479ff233e612e5a30b8120bd16194bc7453e9dfdbec40328ad791850a"), // pragma: allowlist secret
        [(ProvisioningPlatform.MacOS, Architecture.Arm64)] = (
            "aba9ced2dee8d27fecca3dc7feb1a7f9a52caefa1eb46f3271ea66b6e0e6953f", // pragma: allowlist secret
            "bb33421eb8104943f62039656aeb8396a2fbc129a3f83f658217c54ca10c04f2", // pragma: allowlist secret
            "4ea9ce683eb2a3350fb87940161b0c2c15e5d98dff3f410860401c9c9664c11a"), // pragma: allowlist secret
        [(ProvisioningPlatform.Windows, Architecture.X64)] = (
            "6e7241b51e6817ea6a047693d8e6fed13b31819c9a0dd6c5a726e1592d22f6e9", // pragma: allowlist secret
            "c091485e4f0aff4756fb55162f47de3188e052f80dcc2faf01b456ab3bd0795a", // pragma: allowlist secret
            "42c9b96f4fe8a066c2895af28eb6ddfc95cc90ec17d0b7ddb8ced40237418507"), // pragma: allowlist secret
        [(ProvisioningPlatform.Windows, Architecture.Arm64)] = (
            "cadcf7ea4efe3a68728893813643cebe1185e5b1d4be5b96245f65c9a4d5ea41", // pragma: allowlist secret
            "c091485e4f0aff4756fb55162f47de3188e052f80dcc2faf01b456ab3bd0795a", // pragma: allowlist secret
            "42c9b96f4fe8a066c2895af28eb6ddfc95cc90ec17d0b7ddb8ced40237418507"), // pragma: allowlist secret
    };

    public static IReadOnlyDictionary<(ProvisioningPlatform Platform, Architecture Arch), (string ActionlintSha, string HadolintSha, string ShellcheckSha)> GetPinnedChecksumMatrix() =>
        PinnedChecksums;

    public static string ResolveCadenceBinDirectory(string repoRoot, Func<string, string?>? getEnvironmentVariable = null)
    {
        getEnvironmentVariable ??= Environment.GetEnvironmentVariable;
        string? customBinDir = getEnvironmentVariable(CadenceBinDirEnvVar);
        return !string.IsNullOrWhiteSpace(customBinDir)
            ? customBinDir
            : Path.Combine(repoRoot, ".cadence", "bin");
    }

    public static string? ReadPinnedPnpmVersion(string packageJson)
    {
        using var document = JsonDocument.Parse(packageJson);
        if (!document.RootElement.TryGetProperty("packageManager", out var field) || field.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string value = field.GetString() ?? string.Empty;
        if (!value.StartsWith("pnpm@", StringComparison.Ordinal))
        {
            return null;
        }

        string version = value["pnpm@".Length..];
        int hash = version.IndexOf('+', StringComparison.Ordinal);
        return hash >= 0 ? version[..hash] : version;
    }

    public static IReadOnlyList<(string PackageId, string Version, string Command)> ReadLocalDotnetTools(string repoRoot)
    {
        string manifestPath = Path.Combine(repoRoot, ".config", "dotnet-tools.json");
        if (!File.Exists(manifestPath))
        {
            return [];
        }

        using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
        if (!document.RootElement.TryGetProperty("tools", out var tools) || tools.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var results = new List<(string PackageId, string Version, string Command)>();
        foreach (var prop in tools.EnumerateObject())
        {
            string version = prop.Value.TryGetProperty("version", out var verProp) && verProp.ValueKind == JsonValueKind.String
                ? verProp.GetString() ?? string.Empty
                : string.Empty;
            string command = prop.Name;
            if (prop.Value.TryGetProperty("commands", out var cmdsProp) && cmdsProp.ValueKind == JsonValueKind.Array)
            {
                string? firstCommand = cmdsProp.EnumerateArray()
                    .FirstOrDefault(item => item.ValueKind == JsonValueKind.String)
                    .GetString();
                if (!string.IsNullOrWhiteSpace(firstCommand))
                {
                    command = firstCommand;
                }
            }

            results.Add((prop.Name, version, command));
        }

        return results;
    }

    public static DoctorProvisioningResult Provision(
        DoctorProvisioningOptions options,
        IDoctorProvisioningRuntime? runtime = null)
    {
        runtime ??= new DefaultDoctorProvisioningRuntime();
        var steps = new List<DoctorProvisioningStepResult>();

        if (options.LintersOnly)
        {
            ProvisionCliLinters(options.RepoRoot, runtime, steps);
            bool lintersOk = steps.All(s => s.Succeeded || !s.Blocking);
            return new DoctorProvisioningResult(lintersOk, steps);
        }

        string? initialHooksPath = ReadGitHooksPath(options.RepoRoot, runtime);

        if (!VerifyToolchainPrerequisites(options.RepoRoot, runtime, steps))
        {
            return new DoctorProvisioningResult(false, steps);
        }

        ProvisionLocalDotnetTools(options.RepoRoot, runtime, steps);
        ProvisionCliLinters(options.RepoRoot, runtime, steps);

        bool earlyBlockingFailure = steps.Any(s => !s.Succeeded && s.Blocking);
        if (!earlyBlockingFailure)
        {
            ProvisionFrontendWorkspace(options.RepoRoot, runtime, steps);
        }

        ProvisionEnvFile(options.RepoRoot, steps);

        bool anyBlockingFailure = steps.Any(s => !s.Succeeded && s.Blocking);
        if (anyBlockingFailure)
        {
            RestoreInitialGitHooksPathIfMutated(options.RepoRoot, initialHooksPath, runtime);
            return new DoctorProvisioningResult(false, steps);
        }

        if (!options.Minimal)
        {
            ProvisionOptionalPlaywrightChromium(options.RepoRoot, runtime, steps);
        }
        else
        {
            steps.Add(new DoctorProvisioningStepResult(
                "playwright",
                Succeeded: true,
                Blocking: false,
                "Skipped Playwright Chromium download (--minimal)."));
        }

        ProvisionGitHooks(options.RepoRoot, runtime, steps);
        bool succeeded = steps.All(s => s.Succeeded || !s.Blocking);
        return new DoctorProvisioningResult(succeeded, steps);
    }

    public static bool TryGetLinterDescriptors(
        ProvisioningPlatform platform,
        Architecture arch,
        out IReadOnlyList<LinterPinDescriptor> descriptors,
        out string errorMessage)
    {
        descriptors = [];
        errorMessage = string.Empty;

        if (!PinnedChecksums.TryGetValue((platform, arch), out var pins))
        {
            errorMessage = platform == ProvisioningPlatform.Unsupported
                ? "Unsupported operating system for actionlint/hadolint/shellcheck provisioning."
                : $"Unsupported CPU architecture '{arch}' on {platform} for actionlint/hadolint/shellcheck provisioning.";
            return false;
        }

        string actionlintArch = arch == Architecture.Arm64 ? "arm64" : "amd64";
        string actionlintVer = CliLinterGateService.ActionlintVersion;
        string hadolintVer = CliLinterGateService.HadolintVersion;
        string shellcheckVer = CliLinterGateService.ShellcheckVersion;

        string actionlintAsset;
        string hadolintAsset;
        string shellcheckAsset;

        switch (platform)
        {
            case ProvisioningPlatform.Linux:
                actionlintAsset = $"actionlint_{actionlintVer}_linux_{actionlintArch}.tar.gz";
                hadolintAsset = arch == Architecture.Arm64 ? "hadolint-linux-arm64" : "hadolint-linux-x86_64";
                shellcheckAsset = arch == Architecture.Arm64
                    ? $"shellcheck-v{shellcheckVer}.linux.aarch64.tar.xz"
                    : $"shellcheck-v{shellcheckVer}.linux.x86_64.tar.xz";
                break;

            case ProvisioningPlatform.MacOS:
                actionlintAsset = $"actionlint_{actionlintVer}_darwin_{actionlintArch}.tar.gz";
                hadolintAsset = arch == Architecture.Arm64 ? "hadolint-macos-arm64" : "hadolint-macos-x86_64";
                shellcheckAsset = arch == Architecture.Arm64
                    ? $"shellcheck-v{shellcheckVer}.darwin.aarch64.tar.xz"
                    : $"shellcheck-v{shellcheckVer}.darwin.x86_64.tar.xz";
                break;

            case ProvisioningPlatform.Windows:
                actionlintAsset = $"actionlint_{actionlintVer}_windows_{actionlintArch}.zip";
                hadolintAsset = "hadolint-windows-x86_64.exe";
                shellcheckAsset = $"shellcheck-v{shellcheckVer}.zip";
                break;

            default:
                errorMessage = "Unsupported operating system for CLI linter provisioning.";
                return false;
        }

        descriptors =
        [
            new LinterPinDescriptor(
                "actionlint",
                actionlintVer,
                actionlintAsset,
                $"https://github.com/rhysd/actionlint/releases/download/v{actionlintVer}/{actionlintAsset}",
                pins.ActionlintSha,
                "-version"),
            new LinterPinDescriptor(
                "hadolint",
                hadolintVer,
                hadolintAsset,
                $"https://github.com/hadolint/hadolint/releases/download/v{hadolintVer}/{hadolintAsset}",
                pins.HadolintSha,
                "--version"),
            new LinterPinDescriptor(
                "shellcheck",
                shellcheckVer,
                shellcheckAsset,
                $"https://github.com/koalaman/shellcheck/releases/download/v{shellcheckVer}/{shellcheckAsset}",
                pins.ShellcheckSha,
                "--version"),
        ];
        return true;
    }
}
