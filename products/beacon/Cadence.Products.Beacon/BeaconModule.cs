using System;
using System.Net.Http;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Audit;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Consumers;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Endpoints;
using Cadence.Products.Beacon.Epro;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Products.Beacon.Subjects;

using MassTransit;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Cadence.Products.Beacon;

/// <summary>
/// Cadence Beacon modular monolith registration exposing staff workflows under <c>/api/v1/beacon</c>,
/// internal mediated participant workflows under <c>/internal/v1/beacon/participant</c>, and schema <c>beacon</c>.
/// Public participant ingress is isolated in <c>Cadence.Beacon.Portal</c>.
/// </summary>
public sealed class BeaconModule : ICadenceProductModule, ICadenceMassTransitModule, ICadenceProductMiddlewareModule
{
    public string ModuleName => "beacon";

    public string SchemaName => "beacon";

    public string RoutePrefix => "/api/v1/beacon";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddGxPProductPostgres<BeaconDbContext>(configuration, SchemaName);
        services.AddGxPProductSignatureTokens<BeaconDbContext>();
        services.AddGxPBiometricLiveness();
        services.AddBeaconComprehensionAttestation();

        services.AddAuthentication()
            .AddScheme<BeaconInternalEdgeOptions, BeaconInternalEdgeAuthenticationHandler>(
                BeaconInternalEdgeDefaults.Scheme,
                options =>
                {
                    options.InternalKey = configuration[BeaconInternalEdgeProtocol.InternalKeyEnvironmentVariable]
                        ?? configuration[BeaconInternalEdgeProtocol.InternalKeyConfigurationKey];
                });

        services.Configure<DemographicsEncryptionOptions>(options =>
        {
            configuration.GetSection(DemographicsEncryptionOptions.SectionName).Bind(options);
            if (string.IsNullOrWhiteSpace(options.KeyBase64))
            {
                options.KeyBase64 = configuration[DemographicsEncryptionOptions.ConfigurationKey]
                    ?? Environment.GetEnvironmentVariable(DemographicsEncryptionOptions.ConfigurationKey)
                    ?? string.Empty;
            }

            if (options.RetiredKeysBase64.Count == 0)
            {
                string? retiredCsv = configuration[DemographicsEncryptionOptions.RetiredKeysConfigurationKey]
                    ?? Environment.GetEnvironmentVariable(DemographicsEncryptionOptions.RetiredKeysConfigurationKey);
                if (!string.IsNullOrWhiteSpace(retiredCsv))
                {
                    options.RetiredKeysBase64.AddRange(
                        retiredCsv.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                }
            }
        });

        services.TryAddSingleton<IDemographicsKeyProvider, HkdfDemographicsKeyProvider>();
        services.TryAddSingleton<IDemographicsEncryptionService, AesGcmDemographicsEncryptionService>();
        services.TryAddSingleton<DemographicsNormalizationService>();
        services.TryAddScoped<IBeaconSubjectService, BeaconSubjectService>();
        services.TryAddScoped<EConsentCompletedConsumer>();
        services.TryAddScoped<BeaconEligibilityGate>();
        RegisterBiometricLivenessEvaluator(services, configuration);
        services.TryAddScoped<IBeaconConsentService, BeaconConsentService>();
        services.TryAddScoped<BeaconConsentDisclosureEvaluator>();
        services.TryAddScoped<IBeaconOfflineReplayService, BeaconOfflineReplayService>();
        services.TryAddScoped<IBeaconEproIngestionService, BeaconEproIngestionService>();

        string? configuredConnectionString = configuration.GetConnectionString("cadence")
            ?? configuration["POSTGRES_CONNECTION_STRING"];
        if (!string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            services.Replace(ServiceDescriptor.Singleton<IConsentDisclosureAuditService, PostgresBeaconConsentDisclosureAuditService>());
        }
    }

    public void ConfigureMassTransit(IBusRegistrationConfigurator bus, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(configuration);

        bus.AddEntityFrameworkOutbox<BeaconDbContext>(o =>
        {
            o.UsePostgres();
            o.UseBusOutbox();
        });

        bus.AddConsumer<EConsentCompletedConsumer>();
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        // Scope explicit ITenantScope binding strictly to mediated Beacon participant edge requests
        // authenticated under the dedicated BeaconInternalEdge HMAC scheme; all other Platform.Host
        // requests resolve tenant scope via CallerScope.TenantId(httpContext).
        app.UseGxPAuthenticatedTenantScopeBinding(
            BeaconInternalEdgeProtocol.InternalRoutePrefix,
            BeaconInternalEdgeDefaults.Scheme);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapBeaconStaffEndpoints();
        endpoints.MapBeaconInternalParticipantEndpoints();
    }

    private static void RegisterBiometricLivenessEvaluator(IServiceCollection services, IConfiguration configuration)
    {
        BeaconBiometricLivenessOptions livenessOptions = BeaconBiometricLivenessOptions.BindWithFallback(configuration);

        if (livenessOptions.Endpoint is not null)
        {
            HttpBeaconBiometricLivenessEvaluator.ValidateOptions(livenessOptions);

            services.AddHttpClient(BeaconBiometricLivenessOptions.HttpClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(livenessOptions.TimeoutSeconds);
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
            });

            services.AddSingleton(livenessOptions);
            services.TryAddSingleton<IBeaconBiometricLivenessEvaluator>(sp =>
                new HttpBeaconBiometricLivenessEvaluator(
                    sp.GetRequiredService<IHttpClientFactory>(),
                    sp.GetRequiredService<BeaconBiometricLivenessOptions>(),
                    sp.GetService<ILogger<HttpBeaconBiometricLivenessEvaluator>>()));
            return;
        }

        services.TryAddSingleton<IBeaconBiometricLivenessEvaluator>(UnavailableBeaconBiometricLivenessEvaluator.Instance);
        services.AddHostedService<BeaconBiometricLivenessStartupWarningService>();
    }
}
