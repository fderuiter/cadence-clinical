using System;

using Cadence.Core.GxP.Modules;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Endpoints;
using Cadence.Products.Allocate.Randomization;
using Cadence.Products.Allocate.SupplyCustody;
using Cadence.Products.Allocate.Unblinding;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Allocate;

/// <summary>
/// Cadence Allocate modular monolith registration (Tier 3 Contract Freeze, zero UI) exposing blinded
/// randomization, supply kit custody, and strictly governed emergency unblinding under
/// <c>/api/v1/allocate</c> and isolated schema <c>allocate</c>.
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

        services.TryAddSingleton<AllocateStateStore>();
        services.TryAddSingleton<IAllocateRandomizationService, AllocateRandomizationService>();
        services.TryAddSingleton<IAllocateUnblindingService, AllocateUnblindingService>();
        services.TryAddSingleton<IAllocateSupplyCustodyService, AllocateSupplyCustodyService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapAllocateEndpoints();
    }
}
