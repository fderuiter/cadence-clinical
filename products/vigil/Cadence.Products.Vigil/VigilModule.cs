using System;

using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Vigil.Contracts;
using Cadence.Products.Vigil.Endpoints;
using Cadence.Products.Vigil.Persistence;
using Cadence.Products.Vigil.SafetyCases;

using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Vigil;

/// <summary>Composes Vigil staff workflows and its isolated pharmacovigilance datastore.</summary>
public sealed class VigilModule : ICadenceProductModule
{
    public string ModuleName => "vigil";

    public string SchemaName => VigilDbContext.VigilSchemaName;

    public string RoutePrefix => "/api/v1/vigil";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddGxPProductPostgres<VigilDbContext>(configuration, SchemaName,
            options => options.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning)));
        services.AddGxPProductSignatureTokens<VigilDbContext>();
        services.AddScoped<IVigilSafetyCases, VigilSafetyCaseService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapVigilEndpoints(RoutePrefix);
    }
}
