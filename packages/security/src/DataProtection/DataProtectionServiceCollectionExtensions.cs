using System;
using System.IO;
using System.Linq;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Cadence.Security.DataProtection;

/// <summary>
/// Shared registration extensions wiring ASP.NET Core Data Protection ring isolation (<c>SetApplicationName</c>),
/// configurable filesystem persistence, AES-256-GCM key encryption at rest, and fail-closed startup validation.
/// </summary>
public static class DataProtectionServiceCollectionExtensions
{
    /// <summary>
    /// Isolates the host's Data Protection ring with <c>SetApplicationName</c>, persists AES-256-GCM encrypted XML keys
    /// to <c>CADENCE_DATA_PROTECTION_KEYS_PATH</c>, and fails closed at startup without a valid 32-byte Base64
    /// <c>CADENCE_DATA_PROTECTION_KEY</c> (unless running in offline ephemeral test mode).
    /// </summary>
    public static WebApplicationBuilder AddCadenceDataProtection(
        this WebApplicationBuilder builder,
        Action<CadenceDataProtectionOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        string applicationName = CadenceDataProtectionOptions.ResolveFallbackApplicationName(builder.Environment);
        builder.Services.AddDataProtection().SetApplicationName(applicationName);
        builder.Services.AddCadenceDataProtection(configure, defaultApplicationName: applicationName);
        return builder;
    }

    /// <summary>
    /// Isolates the service's Data Protection ring with <c>SetApplicationName</c>, persists AES-256-GCM encrypted XML keys
    /// to <c>CADENCE_DATA_PROTECTION_KEYS_PATH</c>, and fails closed at startup without a valid 32-byte Base64
    /// <c>CADENCE_DATA_PROTECTION_KEY</c> (unless running in offline ephemeral test mode).
    /// </summary>
    public static IServiceCollection AddCadenceDataProtection(
        this IServiceCollection services,
        Action<CadenceDataProtectionOptions>? configure = null) =>
        AddCadenceDataProtection(services, configure, defaultApplicationName: null);

    internal static IServiceCollection AddCadenceDataProtection(
        this IServiceCollection services,
        Action<CadenceDataProtectionOptions>? configure,
        string? defaultApplicationName)
    {
        ArgumentNullException.ThrowIfNull(services);

        var callbackOptions = new CadenceDataProtectionOptions();
        configure?.Invoke(callbackOptions);
        bool hasExplicitCallbackPersistence =
            callbackOptions.EncryptionKeyBase64 is not null || callbackOptions.KeysDirectory is not null;

        string initialApplicationName = ResolveInitialApplicationName(
            callbackOptions.ApplicationName,
            defaultApplicationName,
            services);

        services.AddDataProtection().SetApplicationName(initialApplicationName);

        bool alreadyRegistered = services.Any(
            static d => d.ServiceType == typeof(IValidateOptions<CadenceDataProtectionOptions>)
                && d.ImplementationType == typeof(CadenceDataProtectionOptionsValidator));
        if (!alreadyRegistered)
        {
            services.TryAddEnumerable(
                ServiceDescriptor.Singleton<IValidateOptions<CadenceDataProtectionOptions>, CadenceDataProtectionOptionsValidator>());

            services.AddOptions<CadenceDataProtectionOptions>()
                .Configure<IServiceProvider>((options, sp) =>
                {
                    var configuration = sp.GetService<IConfiguration>();
                    var environment = sp.GetService<IHostEnvironment>();
                    var server = sp.GetService<IServer>();

                    if (configuration is not null)
                    {
                        configuration.GetSection(CadenceDataProtectionOptions.SectionName).Bind(options);
                    }

                    options.ApplicationName = !string.IsNullOrWhiteSpace(options.ApplicationName)
                        ? options.ApplicationName.Trim()
                        : CadenceDataProtectionOptions.ResolveFallbackApplicationName(environment);

                    options.EncryptionKeyBase64 ??= configuration?[CadenceDataProtectionOptions.MasterKeyConfigurationKey];
                    options.KeysDirectory ??= configuration?[CadenceDataProtectionOptions.KeysPathConfigurationKey];
                    options.UseEphemeralKeys = CadenceDataProtectionOptions.ResolveUseEphemeralKeys(
                        options.UseEphemeralKeys,
                        hasExplicitCallbackPersistenceConfig: false,
                        configuration,
                        server);
                })
                .ValidateOnStart();

            services.AddOptions<DataProtectionOptions>()
                .Configure<IOptions<CadenceDataProtectionOptions>>((dpOptions, cadenceDp) =>
                    dpOptions.ApplicationDiscriminator = cadenceDp.Value.EffectiveApplicationName);

            services.AddOptions<KeyManagementOptions>()
                .Configure<IServiceProvider>((keyOptions, sp) =>
                {
                    var dpOptions = sp.GetRequiredService<IOptions<CadenceDataProtectionOptions>>().Value;
                    if (dpOptions.EffectiveUseEphemeralKeys)
                    {
                        keyOptions.XmlRepository = new InMemoryXmlRepository();
                        keyOptions.XmlEncryptor = null;
                        return;
                    }

                    string targetDirectory = dpOptions.ResolveTargetKeysDirectory();
                    Directory.CreateDirectory(targetDirectory);
                    var loggerFactory = sp.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;
                    keyOptions.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(targetDirectory), loggerFactory);
                    keyOptions.XmlEncryptor = new AesGcmXmlEncryptor(
                        dpOptions.EncryptionKeyBase64
                        ?? throw new InvalidOperationException(
                            $"{CadenceDataProtectionOptions.MasterKeyConfigurationKey} is required when Data Protection key persistence is enabled."));
                });
        }

        if (configure is not null)
        {
            services.AddOptions<CadenceDataProtectionOptions>()
                .Configure<IServiceProvider>((options, sp) =>
                {
                    configure(options);
                    var configuration = sp.GetService<IConfiguration>();
                    var server = sp.GetService<IServer>();
                    options.UseEphemeralKeys = CadenceDataProtectionOptions.ResolveUseEphemeralKeys(
                        callbackOptions.UseEphemeralKeys ?? options.UseEphemeralKeys,
                        hasExplicitCallbackPersistence,
                        configuration,
                        server);
                });
        }

        return services;
    }

    private static string ResolveInitialApplicationName(
        string? callbackApplicationName,
        string? defaultApplicationName,
        IServiceCollection services)
    {
        if (!string.IsNullOrWhiteSpace(callbackApplicationName))
        {
            return callbackApplicationName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(defaultApplicationName))
        {
            return defaultApplicationName.Trim();
        }

        return ResolveRegisteredHostApplicationName(services);
    }

    private static string ResolveRegisteredHostApplicationName(IServiceCollection services)
    {
        var environment = services
            .LastOrDefault(static d => d.ServiceType == typeof(IHostEnvironment))
            ?.ImplementationInstance as IHostEnvironment;

        return CadenceDataProtectionOptions.ResolveFallbackApplicationName(environment);
    }
}
