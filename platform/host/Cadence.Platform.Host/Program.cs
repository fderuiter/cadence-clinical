using Cadence.Core.GxP.Modules;
using Cadence.Kernel.Api.Runtime;
using Cadence.Platform.Host;
using Cadence.Security.DependencyInjection;
using Cadence.Telemetry;

using MassTransit;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddCadenceWebDefaults();
builder.Services.AddCadenceSecurity();
builder.Services.AddCadencePlatformCore(builder.Configuration, builder.Environment);
builder.Services.AddCadenceProductModules(builder.Configuration);
builder.Services.AddCadencePlatformOpenApiDocuments();
builder.Services.AddMassTransit(bus =>
{
    bus.ConfigureCadenceProductModules(builder.Services, builder.Configuration);
    bus.UsingInMemory((context, cfg) => cfg.ConfigureEndpoints(context));
});

WebApplication app = builder.Build();
app.UseCadenceWebDefaults();
app.UseCadenceSecurity();
app.UseCadenceOperationAdmissionGate();
app.UseCadenceProductModules();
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
