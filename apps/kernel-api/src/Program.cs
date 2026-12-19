using System.Text.Json;

using Cadence.Database;
using Cadence.Kernel.Api;
using Cadence.Kernel.Api.Runtime;
using Cadence.Kernel.Host;
using Cadence.Kernel.Host.Composition;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Telemetry;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);
builder.AddCadenceWebDefaults();
builder.Services.AddCadenceKernelOpenApiDocuments();
builder.Services.AddCadenceSecurity();

// snake_case on the wire, like Execution, so the generated web clients read the same way.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;

    // A client may send a typed value's "type" member after its other members (ADR-2623).
    options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
});

// The only host that registers kernel persistence (K-XS-2). In production it connects as the application role and
// its migrations and role grant are applied separately with KernelDatabase; a local stack that connects as the
// schema owner sets Database__MigrateOnStartup to true instead.
builder.Services.AddCadencePostgresOptions(builder.Configuration, builder.Environment);
string connectionString = CadenceDatabaseExtensions.ResolvePostgresConnectionString(builder.Configuration, builder.Environment);
KernelMigrationHostedService.Register(builder.Services, builder.Configuration, connectionString);

// Self-registering host slices compose platform operators, persistence, pipeline, products, and endpoint slices.
builder.AddKernelHostSlices(connectionString);

var app = builder.Build();
app.UseCadenceWebDefaults();
app.UseCadenceSecurity();
app.UseCadenceOperationAdmissionGate();
app.MapCadenceHealthAndStatusEndpoints(
    "Cadence.Kernel.Host",
    "kernel",
    "Clinical Kernel API health probe.",
    "Returns the Clinical Kernel API's operational status.");
app.MapKernelHostSlices();

await app.RunAsync();

namespace Cadence.Kernel.Host
{
    /// <summary>The kernel API host's entry point, visible to test and export hosts.</summary>
    public partial class Program
    {
        protected Program()
        {
        }
    }
}
