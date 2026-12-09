using System;
using System.Net.Http;
using System.Text.Json;

using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Time;
using Cadence.Platform.Host;
using Cadence.Products.Allocate;
using Cadence.Products.Assure;
using Cadence.Products.Atlas;
using Cadence.Products.Beacon;
using Cadence.Products.Beacon.Consumers;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Blueprint;
using Cadence.Products.Folio;
using Cadence.Products.Lens;
using Cadence.Products.Lens.Imaging;
using Cadence.Products.Vigil;
using Cadence.Security.DependencyInjection;
using Cadence.Telemetry;

using MassTransit;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddCadenceWebDefaults();
builder.Services.AddCadenceSecurity();
builder.Services.AddSingleton<IClock>(SystemClock.Instance);
builder.Services.AddCadenceCoreGxP();
builder.Services.AddCoreGxPDurableSignatureTokens(builder.Configuration);
builder.Services.AddCadenceProductModule<BlueprintModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<FolioModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<AtlasModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<BeaconModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<AssureModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<AllocateModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<VigilModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<LensModule>(builder.Configuration);
builder.Services.AddTransient<ProductReadCallerHandler>();
if (Uri.TryCreate(builder.Configuration["IMAGING_SERVICE_URL"], UriKind.Absolute, out Uri? imagingAddress))
{
    builder.Services.AddLensImagingEvidenceClient(imagingAddress)
        .AddHttpMessageHandler<ProductReadCallerHandler>();
}

if (Uri.TryCreate(builder.Configuration["KERNEL_SERVICE_URL"], UriKind.Absolute, out Uri? kernelAddress)
    && kernelAddress.Scheme is "http" or "https" && kernelAddress.UserInfo.Length == 0)
{
    builder.Services.AddHttpClient<IGxPClinicalWriteLock, KernelClinicalWriteLock>(client => client.BaseAddress = kernelAddress)
        .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false })
        .AddHttpMessageHandler<ProductReadCallerHandler>();
}

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
});

bool enableKernelPersistence = builder.Configuration.GetValue("PlatformHost:EnableKernelPersistence", defaultValue: true);
string? configuredConnectionString = builder.Configuration.GetConnectionString("cadence")
    ?? builder.Configuration["POSTGRES_CONNECTION_STRING"];

if (enableKernelPersistence && !string.IsNullOrWhiteSpace(configuredConnectionString))
{
    builder.Services.AddCadencePostgresOptions(builder.Configuration, builder.Environment);
    string connectionString = CadenceDatabaseExtensions.ResolvePostgresConnectionString(builder.Configuration, builder.Environment);
    builder.Services.AddKernelPersistence(connectionString);
    builder.Services.AddKernelGrantVisibility();
}

builder.Services.AddMassTransit(x =>
{
    x.AddEntityFrameworkOutbox<BeaconDbContext>(o =>
    {
        o.UsePostgres();
        o.UseBusOutbox();
    });

    x.AddConsumer<EConsentCompletedConsumer>();

    x.UsingInMemory((context, cfg) => cfg.ConfigureEndpoints(context));
});

builder.Services.AddHealthChecks();

WebApplication app = builder.Build();
app.UseCadenceWebDefaults();
app.UseCadenceSecurity();
app.MapCadenceHealthAndStatusEndpoints(
    "Cadence.Platform.Host",
    "platform",
    "Cadence Platform modular monolith health probe.",
    "Returns the Cadence Platform Host operational status.");
app.MapCorePlatformEndpoints();
app.MapCadenceProductModules();

await app.RunAsync();

namespace Cadence.Platform.Host
{
    /// <summary>Platform host entry point exposed for integration test factories.</summary>
    public partial class Program
    {
        protected Program()
        {
        }
    }
}
