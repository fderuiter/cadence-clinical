using System;

using Cadence.Core.GxP.Modules;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Endpoints;
using Cadence.Products.Assure.Quality;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Assure;

/// <summary>
/// Cadence Assure modular monolith registration exposing CtQ, CAPA, DB lock-readiness, study lock,
/// and inspection binder routes under <c>/api/v1/assure</c> and isolated schema <c>assure</c>.
/// </summary>
public sealed class AssureModule : ICadenceProductModule
{
    public string ModuleName => "assure";

    public string SchemaName => "assure";

    public string RoutePrefix => "/api/v1/assure";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IAssureQualityService, AssureQualityService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapAssureEndpoints();
    }
}
