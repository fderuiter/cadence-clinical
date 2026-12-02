using System;

using Cadence.Core.GxP.Modules;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;
using Cadence.Products.Atlas.Documents;
using Cadence.Products.Atlas.Endpoints;
using Cadence.Products.Atlas.Monitoring;
using Cadence.Products.Atlas.Startup;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Atlas;

/// <summary>
/// Cadence Atlas modular monolith registration exposing clinical site operations and eTMF/eISF workflows
/// under <c>/api/v1/atlas</c> and PostgreSQL schema <c>atlas</c>.
/// </summary>
public sealed class AtlasModule : ICadenceProductModule
{
    public string ModuleName => "atlas";

    public string SchemaName => "atlas";

    public string RoutePrefix => "/api/v1/atlas";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IAtlasEssentialDocumentStoragePort, InMemoryAtlasEssentialDocumentStoragePort>();
        services.TryAddSingleton<IAtlasSiteStartupService, AtlasSiteStartupService>();
        services.TryAddSingleton<IAtlasDelegationService, AtlasDelegationService>();
        services.TryAddSingleton<IAtlasMonitoringService, AtlasMonitoringService>();
        services.TryAddSingleton<IAtlasDocumentService, AtlasDocumentService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapAtlasEndpoints();
    }
}
