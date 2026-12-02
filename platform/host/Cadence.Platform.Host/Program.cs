using System.Text.Json;

using Cadence.Core.GxP.Modules;
using Cadence.Database;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Time;
using Cadence.Platform.Host;
using Cadence.Products.Allocate;
using Cadence.Products.Assure;
using Cadence.Products.Atlas;
using Cadence.Products.Beacon;
using Cadence.Products.Blueprint;
using Cadence.Products.Folio;
using Cadence.Security.DependencyInjection;
using Cadence.Telemetry;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddCadenceWebDefaults();
builder.Services.AddCadenceSecurity();
builder.Services.AddSingleton<IClock>(SystemClock.Instance);
builder.Services.AddCadenceCoreGxP();
builder.Services.AddCadenceProductModule<BlueprintModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<FolioModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<AtlasModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<BeaconModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<AssureModule>(builder.Configuration);
builder.Services.AddCadenceProductModule<AllocateModule>(builder.Configuration);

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
}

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
