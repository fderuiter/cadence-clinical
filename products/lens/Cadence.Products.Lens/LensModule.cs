using System;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Modules;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Endpoints;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Lens.ReferenceRanges;
using Cadence.Products.Lens.ReferenceRanges.Import;

using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Lens;

/// <summary>Registers the Lens persistence and staff workflow routes.</summary>
public sealed class LensModule : ICadenceProductModule
{
    /// <inheritdoc />
    public string ModuleName => "lens";

    /// <inheritdoc />
    public string SchemaName => LensDbContext.LensSchemaName;

    /// <inheritdoc />
    public string RoutePrefix => "/api/v1/lens";

    /// <inheritdoc />
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddGxPProductPostgres<LensDbContext>(
            configuration,
            SchemaName,
            static options => options.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning)));
        services.AddScoped<LensCommands>();
        services.AddScoped<LensReferenceRangeService>();
        services.AddScoped<IGxPCommandHandler<LensReviseReferenceRange, LensWriteResult>>(
            provider => provider.GetRequiredService<LensReferenceRangeService>());
        services.AddSingleton<IUcumNormalizationService, UcumNormalizationService>();
        services.AddScoped<LensLabImportService>();
        services.AddScoped<IGxPCommandHandler<LensCommitLabImport, BulkLabRangeImportJobResponse>>(
            provider => provider.GetRequiredService<LensLabImportService>());
        RegisterHandler<LensCreateReferenceRange>();
        RegisterHandler<LensFlagLabObservation>();
        RegisterHandler<LensRecordImagingReview>();
        RegisterHandler<LensRecordTelemetry>();

        void RegisterHandler<TCommand>()
            where TCommand : IGxPCommand<LensWriteResult> =>
            services.AddScoped<IGxPCommandHandler<TCommand, LensWriteResult>>(provider => provider.GetRequiredService<LensCommands>() as IGxPCommandHandler<TCommand, LensWriteResult>
                ?? throw new InvalidOperationException($"Lens command is not registered: {typeof(TCommand).Name}"));
    }

    /// <inheritdoc />
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapLensEndpoints();
    }
}
