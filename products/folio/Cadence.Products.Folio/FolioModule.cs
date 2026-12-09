using System;

using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Folio.Coding;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Endpoints;
using Cadence.Products.Folio.ESource;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Folio.Subjects;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Folio;

/// <summary>
/// Cadence Folio modular monolith registration exposing durable eSource attestation, medical coding synonyms,
/// and Core enrollment synchronization routes under <c>/api/v1/folio</c> and isolated schema <c>folio</c>.
/// Core EDC workflows execute through <c>Cadence.Products.Folio.Ecrf</c> (<c>/api/v1/execution/forms/*</c>, ADR-PLATFORM-20261209).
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
        services.AddGxPProductSignatureTokens<FolioDbContext>();

        services.TryAddScoped<IFolioESourceService, FolioESourceService>();
        services.TryAddScoped<IFolioFormReader, FolioFormReader>();
        services.TryAddSingleton<IFolioEnrollmentSyncService, FolioEnrollmentSyncService>();
        services.TryAddScoped<IFolioSynonymImportService, SynonymImportService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapFolioEndpoints();
    }
}
