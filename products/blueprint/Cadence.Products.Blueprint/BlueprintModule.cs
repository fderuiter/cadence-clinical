using System;

using Cadence.Core.GxP.Modules;
using Cadence.Products.Blueprint.Assurance;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Endpoints;
using Cadence.Products.Blueprint.Persistence;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Blueprint;

/// <summary>
/// Cadence Blueprint modular monolith registration exposing protocol compilation and amendment impact routes
/// under <c>/api/v1/blueprint</c> and isolated schema <c>blueprint</c>.
/// </summary>
public sealed class BlueprintModule : ICadenceProductModule
{
    public string ModuleName => "blueprint";

    public string SchemaName => "blueprint";

    public string RoutePrefix => "/api/v1/blueprint";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddGxPProductPostgres<BlueprintDbContext>(configuration, SchemaName);
        services.TryAddScoped<IBlueprintCompilerService, BlueprintCompilerService>();
        services.TryAddScoped<IBlueprintPromotionService, BlueprintPromotionService>();
        services.TryAddScoped<IBlueprintAssuranceService, BlueprintAssuranceService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapBlueprintEndpoints();
    }
}
