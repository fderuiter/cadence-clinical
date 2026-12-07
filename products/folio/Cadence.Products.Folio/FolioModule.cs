using System;

using Cadence.Core.GxP.Modules;
using Cadence.Products.Folio.Coding;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.EditChecks;
using Cadence.Products.Folio.Endpoints;
using Cadence.Products.Folio.ESource;
using Cadence.Products.Folio.Forms;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Folio.Queries;
using Cadence.Products.Folio.Sdv;
using Cadence.Products.Folio.Subjects;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Folio;

/// <summary>
/// Cadence Folio modular monolith registration exposing eCRF forms, edit checks, queries, SDV, eSource,
/// and Core enrollment synchronization routes under <c>/api/v1/folio</c> and isolated schema <c>folio</c>.
/// </summary>
public sealed class FolioModule : ICadenceProductModule
{
    public string ModuleName => "folio";

    public string SchemaName => "folio";

    public string RoutePrefix => "/api/v1/folio";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddGxPProductPostgres<FolioDbContext>(configuration, SchemaName);

        services.TryAddSingleton<IFolioFormService, FolioFormService>();
        services.TryAddSingleton<IFolioEditCheckService, FolioEditCheckService>();
        services.TryAddSingleton<IFolioQueryService, FolioQueryService>();
        services.TryAddSingleton<IFolioSdvService, FolioSdvService>();
        services.TryAddSingleton<IFolioESourceService, FolioESourceService>();
        services.TryAddSingleton<IFolioEnrollmentSyncService, FolioEnrollmentSyncService>();
        services.TryAddScoped<IFolioSynonymImportService, SynonymImportService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapFolioEndpoints();
    }
}
