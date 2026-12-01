using System;
using System.IO;
using System.Linq;
using System.Reflection;

using Cadence.Security.FieldProtection;

using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Cadence.Security.DataProtection;

/// <summary>
/// Options controlling ASP.NET Core Data Protection key-ring isolation, filesystem persistence,
/// and AES-256-GCM key encryption at rest across Cadence .NET hosts (ADR-2260, ADR-2494).
/// </summary>
public sealed class CadenceDataProtectionOptions
{
    /// <summary>Configuration section binding hierarchical Data Protection settings.</summary>
    public const string SectionName = "DataProtection";

    /// <summary>Environment variable and configuration key supplying the 32-byte Base64 AES-256-GCM master key.</summary>
    public const string MasterKeyConfigurationKey = "CADENCE_DATA_PROTECTION_KEY";

    /// <summary>Environment variable and configuration key overriding the persistent Data Protection key root directory.</summary>
    public const string KeysPathConfigurationKey = "CADENCE_DATA_PROTECTION_KEYS_PATH";

    /// <summary>Hierarchical configuration key toggling ephemeral in-memory keys in offline test hosts.</summary>
    public const string UseEphemeralKeysConfigurationKey = "DataProtection:UseEphemeralKeys";

    /// <summary>Default container volume mount path provisioned with <c>app:app</c> ownership in <c>docker/Dockerfile.dotnet</c>.</summary>
    public const string DefaultContainerKeysPath = "/var/lib/cadence/dpkeys";

    private const string TestServerTypeName = "Microsoft.AspNetCore.TestHost.TestServer";

    /// <summary>
    /// Explicit application discriminator isolating this service's Data Protection key ring via <c>SetApplicationName</c>.
    /// Defaults to <see cref="IHostEnvironment.ApplicationName"/>.
    /// </summary>
    public string? ApplicationName { get; set; }

    /// <summary>
    /// Base64-encoded 32-byte (256-bit) master key encrypting Data Protection XML keys at rest with AES-256-GCM.
    /// Bound from <c>DataProtection:EncryptionKeyBase64</c> or <c>CADENCE_DATA_PROTECTION_KEY</c>.
    /// Required whenever <see cref="EffectiveUseEphemeralKeys"/> is <see langword="false"/>.
    /// </summary>
    public string? EncryptionKeyBase64 { get; set; }

    /// <summary>
    /// Root filesystem directory where Data Protection XML key files are persisted.
    /// Bound from <c>DataProtection:KeysDirectory</c> or <c>CADENCE_DATA_PROTECTION_KEYS_PATH</c>.
    /// </summary>
    public string? KeysDirectory { get; set; }

    /// <summary>
    /// When <see langword="true"/>, keeps Data Protection keys in process memory (<see cref="InMemoryXmlRepository"/>)
    /// and writes nothing to host disk. Offline <c>TestServer</c> and <c>StartupValidationFactory</c> hosts default to
    /// <see langword="true"/> unless persistence settings are explicitly supplied; real hosts default to <see langword="false"/>.
    /// </summary>
    public bool? UseEphemeralKeys { get; set; }

    /// <summary>
    /// When <see langword="true"/> (default), stores each service's XML key files in a per-application subdirectory
    /// beneath <see cref="KeysDirectory"/> so services mounting one shared volume do not contend on key creation while
    /// replicas of the same service share their ring.
    /// </summary>
    public bool IsolateSubdirectoryByApplicationName { get; set; } = true;

    /// <summary>Resolved non-empty application name passed to <c>SetApplicationName</c>.</summary>
    public string EffectiveApplicationName =>
        !string.IsNullOrWhiteSpace(ApplicationName)
            ? ApplicationName.Trim()
            : ResolveFallbackApplicationName(environment: null);

    /// <summary>True when this host runs with ephemeral in-memory keys rather than filesystem persistence.</summary>
    public bool EffectiveUseEphemeralKeys => UseEphemeralKeys ?? false;

    /// <summary>
    /// Resolves the target filesystem directory for this service's XML key repository, including the per-service
    /// subdirectory when <see cref="IsolateSubdirectoryByApplicationName"/> is enabled.
    /// </summary>
    public string ResolveTargetKeysDirectory()
    {
        string baseDirectory = !string.IsNullOrWhiteSpace(KeysDirectory)
            ? KeysDirectory.Trim()
            : GetDefaultWorkstationKeysDirectory();

        return IsolateSubdirectoryByApplicationName
            ? Path.Combine(baseDirectory, SanitizeDirectorySegment(EffectiveApplicationName))
            : baseDirectory;
    }

    internal static string ResolveFallbackApplicationName(IHostEnvironment? environment)
    {
        if (!string.IsNullOrWhiteSpace(environment?.ApplicationName))
        {
            return environment.ApplicationName.Trim();
        }

        string? entryAssemblyName = Assembly.GetEntryAssembly()?.GetName().Name;
        return !string.IsNullOrWhiteSpace(entryAssemblyName)
            ? entryAssemblyName.Trim()
            : "Cadence.Service";
    }

    internal static string GetDefaultWorkstationKeysDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return !string.IsNullOrWhiteSpace(localAppData)
            ? Path.Combine(localAppData, "cadence", "dpkeys")
            : Path.Combine(Path.GetTempPath(), "cadence-dpkeys");
    }

    internal static bool ResolveUseEphemeralKeys(
        bool? explicitCallbackFlag,
        bool hasExplicitCallbackPersistenceConfig,
        IConfiguration? configuration,
        IServer? server)
    {
        if (explicitCallbackFlag.HasValue)
        {
            return explicitCallbackFlag.Value;
        }

        string? configuredEphemeral = configuration?[UseEphemeralKeysConfigurationKey];
        if (!string.IsNullOrWhiteSpace(configuredEphemeral) && bool.TryParse(configuredEphemeral.Trim(), out bool parsedEphemeral))
        {
            return parsedEphemeral;
        }

        if (hasExplicitCallbackPersistenceConfig || HasExplicitPersistenceConfiguration(configuration))
        {
            return false;
        }

        if (server is null)
        {
            return true;
        }

        string? serverTypeName = server.GetType().FullName;
        return string.Equals(serverTypeName, TestServerTypeName, StringComparison.Ordinal);
    }

    private static bool HasExplicitPersistenceConfiguration(IConfiguration? configuration)
    {
        if (configuration is null)
        {
            return false;
        }

        return configuration[MasterKeyConfigurationKey] is not null
            || configuration[KeysPathConfigurationKey] is not null
            || configuration[$"{SectionName}:{nameof(EncryptionKeyBase64)}"] is not null
            || configuration[$"{SectionName}:{nameof(KeysDirectory)}"] is not null;
    }

    private static string SanitizeDirectorySegment(string applicationName)
    {
        char[] invalidChars = Path.GetInvalidFileNameChars();
        char[] sanitized = applicationName
            .Select(ch => invalidChars.Contains(ch) || char.IsWhiteSpace(ch) ? '_' : ch)
            .ToArray();
        string result = new string(sanitized).Trim('.');
        return result.Length > 0 ? result : "Cadence.Service";
    }
}

internal sealed class CadenceDataProtectionOptionsValidator : IValidateOptions<CadenceDataProtectionOptions>
{
    public ValidateOptionsResult Validate(string? name, CadenceDataProtectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.EffectiveApplicationName))
        {
            return ValidateOptionsResult.Fail("DataProtection:ApplicationName must not be empty or whitespace.");
        }

        if (options.EffectiveUseEphemeralKeys)
        {
            return ValidateOptionsResult.Success;
        }

        if (string.IsNullOrWhiteSpace(options.EncryptionKeyBase64))
        {
            return ValidateOptionsResult.Fail(
                $"{CadenceDataProtectionOptions.MasterKeyConfigurationKey} must be set to a base64-encoded {FieldProtectionKey.KeySizeBytes}-byte AES-256-GCM master key (generate with 'openssl rand -base64 {FieldProtectionKey.KeySizeBytes}').");
        }

        if (!FieldProtectionKey.IsValid(options.EncryptionKeyBase64))
        {
            return ValidateOptionsResult.Fail(
                $"{CadenceDataProtectionOptions.MasterKeyConfigurationKey} must be a valid base64-encoded {FieldProtectionKey.KeySizeBytes}-byte AES-256-GCM master key.");
        }

        string targetDirectory = options.ResolveTargetKeysDirectory();
        if (string.IsNullOrWhiteSpace(targetDirectory) || targetDirectory.Contains('\0', StringComparison.Ordinal))
        {
            return ValidateOptionsResult.Fail(
                $"{CadenceDataProtectionOptions.KeysPathConfigurationKey} must resolve to a valid filesystem directory path.");
        }

        return ValidateOptionsResult.Success;
    }
}
