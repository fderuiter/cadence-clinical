using System;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Disposition;
using Cadence.Products.Assure.Endpoints;
using Cadence.Products.Assure.Kri;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;

using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Assure;

/// <summary>
/// Cadence Assure modular monolith registration exposing CtQ, CAPA, DB lock-readiness, study lock,
/// inspection binder, KRI monitoring, and release-disposition routes under <c>/api/v1/assure</c>
/// and isolated PostgreSQL schema <c>assure</c>.
/// </summary>
public sealed class AssureModule : ICadenceProductModule
{
    public string ModuleName => "assure";

    public string SchemaName => AssureDbContext.AssureSchemaName;

    public string RoutePrefix => "/api/v1/assure";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddGxPProductPostgres<AssureDbContext>(
            configuration,
            SchemaName,
            static options => options.ConfigureWarnings(
                static warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning)));
        services.AddGxPProductSignatureTokens<AssureDbContext>();

        string? configuredConnectionString = configuration.GetConnectionString("cadence")
            ?? configuration["POSTGRES_CONNECTION_STRING"];
        if (!string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            services.Replace(ServiceDescriptor.Singleton<IGxPMerkleAuditService, PostgresGxPMerkleAuditService<AssureDbContext>>());
        }

        services.TryAddScoped<IAssureCtqCapaService, AssureCtqCapaService>();
        services.TryAddScoped<IAssureLockGovernanceService, AssureLockGovernanceService>();
        services.TryAddScoped<IAssureInspectionBinderService, AssureInspectionBinderService>();
        services.TryAddScoped<IAssureQualityService, AssureQualityService>();
        services.TryAddScoped<IAssureKriMonitoringService, AssureKriMonitoringService>();
        services.TryAddScoped<IAssureReleaseDispositionService, AssureReleaseDispositionService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapAssureEndpoints();
    }
}
