using System;
using System.Globalization;

using Amazon.S3;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Time;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Cadence.Storage;

/// <summary>
/// Registers independent WORM S3 audit checkpoint custody (<see cref="S3WormAuditCheckpointCustodySink"/>) and the
/// fail-closed <see cref="AuditCheckpointCustodyStartupCheck"/> (<c>PLAT-FEAT-703</c> Req 5).
/// </summary>
public static class AuditCheckpointCustodyServiceCollectionExtensions
{
    /// <summary>
    /// Configures <see cref="IAuditCheckpointCustodySink"/> from <c>AuditCheckpointCustody</c> /
    /// <c>CADENCE_AUDIT_CHECKPOINT_CUSTODY_*</c> settings and registers <see cref="AuditCheckpointCustodyStartupCheck"/>
    /// to fail closed outside <c>Development</c> and <c>Testing</c> when independent custody is not configured.
    /// </summary>
    public static IServiceCollection AddAuditCheckpointCustody(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        AuditCheckpointCustodyOptions options = BindOptions(configuration);
        bool isDevOrTest = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        string normalizedProvider = (options.Provider ?? string.Empty).Trim().ToLowerInvariant();

        bool hasExplicitS3Config = normalizedProvider is "s3" or "minio"
            || (!string.IsNullOrWhiteSpace(options.BucketName) && normalizedProvider != "logging");

        if (hasExplicitS3Config)
        {
            string inferredProvider = string.IsNullOrWhiteSpace(options.ServiceUrl) ? "s3" : "minio";
            AuditCheckpointCustodyOptions effective = string.IsNullOrWhiteSpace(normalizedProvider)
                ? options with { Provider = inferredProvider }
                : options;

            effective.Validate(requireProductionMinimums: !isDevOrTest);

            services.TryAddSingleton<IClock>(SystemClock.Instance);
            services.Replace(ServiceDescriptor.Singleton(effective));
            services.Replace(ServiceDescriptor.Singleton<IAuditCheckpointCustodySink>(sp =>
            {
                IAmazonS3 client = StorageServiceCollectionExtensions.CreateClient(effective.ToS3StorageOptions());
                IClock clock = sp.GetRequiredService<IClock>();
                return new S3WormAuditCheckpointCustodySink(client, effective, clock);
            }));
        }
        else if (!string.IsNullOrWhiteSpace(normalizedProvider) && normalizedProvider != "logging")
        {
            options.Validate(requireProductionMinimums: !isDevOrTest);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, AuditCheckpointCustodyStartupCheck>());
        return services;
    }

    internal static AuditCheckpointCustodyOptions BindOptions(IConfiguration configuration)
    {
        IConfigurationSection section = configuration.GetSection(AuditCheckpointCustodyOptions.SectionName);
        var bound = section.Get<AuditCheckpointCustodyOptions>() ?? new AuditCheckpointCustodyOptions();

        string? provider = FirstNonEmpty(
            configuration[AuditCheckpointCustodyOptions.ProviderEnvironmentVariable],
            bound.Provider);
        string bucketName = FirstNonEmpty(
            configuration[AuditCheckpointCustodyOptions.BucketNameEnvironmentVariable],
            bound.BucketName) ?? string.Empty;
        string region = FirstNonEmpty(
            configuration[AuditCheckpointCustodyOptions.RegionEnvironmentVariable],
            bound.Region) ?? "us-east-1";
        string? serviceUrl = FirstNonEmpty(
            configuration[AuditCheckpointCustodyOptions.ServiceUrlEnvironmentVariable],
            bound.ServiceUrl);
        bool? forcePathStyle = ParseOptionalBool(configuration[AuditCheckpointCustodyOptions.ForcePathStyleEnvironmentVariable])
            ?? bound.ForcePathStyle;
        string? sse = configuration[AuditCheckpointCustodyOptions.ServerSideEncryptionEnvironmentVariable]
            ?? bound.ServerSideEncryption;
        string lockMode = FirstNonEmpty(
            configuration[AuditCheckpointCustodyOptions.ObjectLockModeEnvironmentVariable],
            bound.ObjectLockMode) ?? "Compliance";
        int retentionDays = ParseOptionalInt(configuration[AuditCheckpointCustodyOptions.RetentionDaysEnvironmentVariable])
            ?? bound.RetentionDays;
        string? accessKeyId = FirstNonEmpty(
            configuration[AuditCheckpointCustodyOptions.AccessKeyIdEnvironmentVariable],
            bound.AccessKeyId);
        string? secretAccessKey = FirstNonEmpty(
            configuration[AuditCheckpointCustodyOptions.SecretAccessKeyEnvironmentVariable],
            bound.SecretAccessKey);

        return new AuditCheckpointCustodyOptions
        {
            Provider = provider,
            BucketName = bucketName,
            Region = region,
            ServiceUrl = serviceUrl,
            ForcePathStyle = forcePathStyle,
            ServerSideEncryption = sse,
            ObjectLockMode = lockMode,
            RetentionDays = retentionDays,
            AccessKeyId = accessKeyId,
            SecretAccessKey = secretAccessKey,
        };
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (string? candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return null;
    }

    private static bool? ParseOptionalBool(string? value) =>
        bool.TryParse(value, out bool parsed) ? parsed : null;

    private static int? ParseOptionalInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
}
