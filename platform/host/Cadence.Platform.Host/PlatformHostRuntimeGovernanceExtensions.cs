using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api.Runtime;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Validation;
using Cadence.Telemetry;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Cadence.Platform.Host;

/// <summary>
/// Registers unified runtime governance ports, operation-family readiness checks, alert redaction,
/// always-on startup compatibility envelope verification, and fallback incident logging on
/// <c>Cadence.Platform.Host</c> (including when <c>EnableKernelPersistence=false</c>).
/// </summary>
internal static class PlatformHostRuntimeGovernanceExtensions
{
    public static IServiceCollection AddPlatformHostRuntimeGovernance(
        this IServiceCollection services,
        IConfiguration configuration,
        IHealthChecksBuilder healthChecks)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(healthChecks);

        KernelRuntimeStartupGuard.EnsureNoRoutineDestructiveResetRequested(configuration);

        services.TryAddSingleton<IAlertPayloadRedactor>(AllowlistAlertPayloadRedactor.Instance);
        services.TryAddSingleton<IVersionOverlapEnvelopeValidator>(VersionOverlapEnvelopeValidator.Instance);
        services.TryAddSingleton<ISecretBindingReachabilityChecker, ConfigurationSecretBindingReachabilityChecker>();
        services.TryAddSingleton<IRuntimeReleaseStateReader>(sp =>
        {
            IConfiguration runtimeConfig = sp.GetRequiredService<IConfiguration>();
            string? connectionString = runtimeConfig.GetConnectionString("cadence")
                ?? runtimeConfig["POSTGRES_CONNECTION_STRING"];
            return new PostgresRuntimeReleaseStateReader(connectionString ?? string.Empty, runtimeConfig);
        });
        services.AddHostedService<PlatformRuntimeStartupGuardHostedService>();
        services.TryAddSingleton(new RuntimeHostIdentity(
            HostName: "Cadence.Platform.Host",
            ActiveReleaseDigest: configuration["RELEASE_IMAGE_DIGEST"],
            ActiveConfigRevisionId: configuration["CONFIG_REVISION_ID"]));

        bool hasRemoteKernel = Uri.TryCreate(configuration["KERNEL_SERVICE_URL"], UriKind.Absolute, out Uri? kernelAddress)
            && kernelAddress.Scheme is "http" or "https"
            && kernelAddress.UserInfo.Length == 0;
        if (hasRemoteKernel)
        {
            services.AddHttpClient("KernelValidationReadiness", client =>
                {
                    client.BaseAddress = kernelAddress;
                    client.Timeout = KernelValidationReadinessDependency.DefaultProbeTimeout;
                })
                .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false });
        }

        services.TryAddSingleton(sp =>
            new KernelValidationReadinessDependency(
                CreatePlatformValidationReadinessProbe(sp, hasRemoteKernel),
                sp.GetService<IClock>() ?? SystemClock.Instance));
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IOperationFamilyReadinessDependency, KernelValidationReadinessDependency>(
                sp => sp.GetRequiredService<KernelValidationReadinessDependency>()));

        services.TryAddSingleton<IOperationFamilyRequalificationLatchStore>(sp =>
            new InMemoryOperationFamilyRequalificationLatchStore(sp.GetService<IClock>() ?? SystemClock.Instance));
        services.TryAddSingleton<IOperationFamilyReadinessEvaluator>(sp =>
            new KernelOperationFamilyReadinessEvaluator(
                sp.GetServices<IOperationFamilyReadinessDependency>(),
                sp.GetService<IClock>() ?? SystemClock.Instance,
                sp.GetService<RuntimeHostIdentity>(),
                sp.GetService<IOperationFamilyRequalificationLatchStore>()));

        services.TryAddSingleton<IOperationalIncidentLog, InMemoryOperationalIncidentLog>();
        services.TryAddSingleton<OperationFamilyReadinessHealthCheck>();

        healthChecks.AddCheck<OperationFamilyReadinessHealthCheck>(
            "operation-family-readiness",
            tags: [CadenceTelemetryExtensions.ReadinessTag]);

        return services;
    }

    private static Func<CancellationToken, Task<(bool IsHealthy, string Reason)>> CreatePlatformValidationReadinessProbe(
        IServiceProvider services,
        bool hasRemoteKernel)
    {
        IConceptRegistry? concepts = services.GetService<IConceptRegistry>();
        IStandardsRegistry? standards = services.GetService<IStandardsRegistry>();
        IValidationFindings? validationFindings = services.GetService<IValidationFindings>();
        if (concepts is not null && standards is not null && validationFindings is not null)
        {
            return KernelValidationReadinessDependency.CreateLiveRegistryProbe(concepts, standards, validationFindings);
        }

        if (hasRemoteKernel)
        {
            IHttpClientFactory httpClientFactory = services.GetRequiredService<IHttpClientFactory>();
            return async ct =>
            {
                try
                {
                    using HttpClient client = httpClientFactory.CreateClient("KernelValidationReadiness");
                    using HttpResponseMessage response = await client.GetAsync("/healthz/ready", ct).ConfigureAwait(false);
                    return response.IsSuccessStatusCode
                        ? (true, "Remote kernel validation and terminology readiness verified via /healthz/ready.")
                        : (false, $"Remote kernel validation and terminology readiness returned HTTP {(int)response.StatusCode}.");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    return (false, $"Remote kernel validation and terminology readiness probe failed ({ex.GetType().Name}).");
                }
            };
        }

        return static _ => Task.FromResult((
            false,
            "No validation or terminology readiness source is configured (enable kernel persistence or configure KERNEL_SERVICE_URL)."));
    }

    private sealed class InMemoryOperationalIncidentLog : IOperationalIncidentLog
    {
        private readonly ConcurrentQueue<OperationalIncidentRecord> _incidents = new();

        public Task<OperationalIncidentRecord> RecordAsync(
            OperationalIncidentRecord incident,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(incident);
            if (incident.TenantId.IsEmpty)
            {
                throw new ArgumentException("TenantId is required.", nameof(incident));
            }

            OperationalIncidentRecord stored = incident.IncidentId == Guid.Empty
                ? incident with { IncidentId = Guid.NewGuid() }
                : incident;
            _incidents.Enqueue(stored);
            return Task.FromResult(stored);
        }

        public Task<IReadOnlyList<OperationalIncidentRecord>> ListAsync(
            OperationalIncidentQuery query,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(query);
            int limit = Math.Clamp(query.Limit, 1, 200);
            IEnumerable<OperationalIncidentRecord> filtered = _incidents
                .Where(i => i.TenantId == query.TenantId);

            if (query.AffectedFamily.HasValue)
            {
                filtered = filtered.Where(i => i.AffectedFamily == query.AffectedFamily.Value);
            }

            if (!string.IsNullOrWhiteSpace(query.ScopeKey))
            {
                string key = query.ScopeKey.Trim();
                filtered = filtered.Where(i => string.Equals(i.ScopeKey, key, StringComparison.Ordinal));
            }

            IReadOnlyList<OperationalIncidentRecord> result = filtered
                .OrderByDescending(i => i.OccurredAtUtc)
                .Take(limit)
                .ToList();
            return Task.FromResult(result);
        }
    }

    private sealed class PlatformRuntimeStartupGuardHostedService(
        IConfiguration configuration,
        IVersionOverlapEnvelopeValidator envelopeValidator,
        IRuntimeReleaseStateReader releaseStateReader) : IHostedLifecycleService
    {
        public async Task StartingAsync(CancellationToken cancellationToken)
        {
            KernelRuntimeStartupGuard.EnsureNoRoutineDestructiveResetRequested(configuration);
            await KernelRuntimeStartupGuard.EnsureReleaseCompatibilityEnvelopeAsync(
                configuration,
                envelopeValidator,
                releaseStateReader,
                cancellationToken).ConfigureAwait(false);
        }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
