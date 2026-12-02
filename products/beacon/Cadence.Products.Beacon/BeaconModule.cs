using System;

using Cadence.Core.GxP.Modules;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Endpoints;
using Cadence.Products.Beacon.OfflineSync;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Beacon;

/// <summary>
/// Cadence Beacon modular monolith registration exposing staff workflows under <c>/api/v1/beacon</c>
/// and schema <c>beacon</c>. Participant ingress is isolated in <c>Cadence.Beacon.Portal</c>.
/// </summary>
public sealed class BeaconModule : ICadenceProductModule
{
    public string ModuleName => "beacon";

    public string SchemaName => "beacon";

    public string RoutePrefix => "/api/v1/beacon";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<BeaconWorkflowStore>();
        services.TryAddSingleton<IBeaconConsentService, BeaconConsentService>();
        services.TryAddSingleton<IBeaconOfflineReplayService, BeaconOfflineReplayService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapBeaconStaffEndpoints();
    }
}
