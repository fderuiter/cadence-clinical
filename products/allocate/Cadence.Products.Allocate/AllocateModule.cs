using System;
using System.Linq;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Allocate.Cgt;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Devices;
using Cadence.Products.Allocate.Endpoints;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Randomization;
using Cadence.Products.Allocate.Security;
using Cadence.Products.Allocate.SupplyCustody;
using Cadence.Products.Allocate.Unblinding;

using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Allocate;

/// <summary>
/// Product module definition for Cadence Allocate owning schema <c>allocate</c> and blinding boundaries.
/// </summary>
public sealed class AllocateModule : ICadenceProductModule
{
    public string ModuleName => "allocate";

    public string SchemaName => "allocate";

    public string RoutePrefix => "/api/v1/allocate";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddGxPProductPostgres<AllocateDbContext>(
            configuration,
            SchemaName,
            static options =>
            {
                options.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning));
                options.AddInterceptors(AllocateBlindingScopeConnectionInterceptor.Instance);
            });
        ServiceDescriptor? defaultVerifier = services.FirstOrDefault(
            static d => d.ServiceType == typeof(IGxPProductAuditVerifier)
                && d.ImplementationType == typeof(PostgresGxPProductAuditVerifier<AllocateDbContext>));
        if (defaultVerifier is not null)
        {
            services.Remove(defaultVerifier);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IGxPProductAuditVerifier, AllocateProductAuditVerifier>());
        services.AddGxPProductSignatureTokens<AllocateDbContext>();

        services.Configure<AllocationProtectionOptions>(options =>
        {
            options.KeyBase64 = configuration[AllocationProtectionOptions.ConfigurationKey]
                ?? Environment.GetEnvironmentVariable(AllocationProtectionOptions.ConfigurationKey);
        });
        services.Configure<CgtBarcodeProtectionOptions>(options =>
        {
            options.KeyBase64 = configuration[CgtBarcodeProtectionOptions.ConfigurationKey]
                ?? Environment.GetEnvironmentVariable(CgtBarcodeProtectionOptions.ConfigurationKey);
        });

        services.TryAddSingleton<IAllocationProtector, AesGcmAllocationProtector>();
        services.TryAddSingleton<AllocateDualSignatureReplayStore>();
        services.TryAddScoped<AllocateDualSignatureVerifier>();
        services.TryAddSingleton<IAllocateDeviceEventPublisher, NullAllocateDeviceEventPublisher>();

        services.TryAddScoped<IAllocateRandomizationService, AllocateRandomizationService>();
        services.TryAddScoped<IAllocateUnblindingService, AllocateUnblindingService>();
        services.TryAddScoped<IAllocateSupplyCustodyService, AllocateSupplyCustodyService>();
        services.TryAddSingleton<IAllocateUnblindingNotificationSink, LoggingAllocateUnblindingNotificationSink>();
        services.TryAddScoped<IAllocateUnblindingNotificationDispatcher, AllocateUnblindingNotificationDispatcher>();
        services.AddHostedService<AllocateUnblindingNotificationWorker>();

        services.TryAddScoped<IAllocateSchemeGovernanceService, AllocateSchemeGovernanceService>();
        services.TryAddScoped<IAllocateIpKitService, AllocateIpKitService>();
        services.TryAddScoped<IAllocateCgtService, AllocateCgtService>();
        services.TryAddScoped<IAllocateDeviceService, AllocateDeviceService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapAllocateEndpoints();
    }
}
