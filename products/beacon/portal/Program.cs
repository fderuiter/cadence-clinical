using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Endpoints;
using Cadence.Products.Beacon.OfflineSync;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddCadenceCoreGxP();
builder.Services.TryAddSingleton<BeaconWorkflowStore>();
builder.Services.TryAddSingleton<IBeaconConsentService, BeaconConsentService>();
builder.Services.TryAddSingleton<IBeaconOfflineReplayService, BeaconOfflineReplayService>();

string signingSecret = builder.Configuration["BeaconPortal:ParticipantTokenSecret"]
    ?? "cadence-beacon-portal-participant-edge-signing-key-v1";
builder.Services.AddSingleton<IParticipantTokenValidator>(new HmacParticipantTokenValidator(signingSecret));
builder.Services.AddSingleton<IGxPScopeGuard, ParticipantPortalScopeGuard>();

WebApplication app = builder.Build();

app.UseMiddleware<ParticipantPortalPerimeterMiddleware>();

app.MapGet("/healthz/live", () => TypedResults.Ok(new { status = "live", host = "Cadence.Beacon.Portal" }))
    .AllowAnonymous();

app.MapGet("/healthz/ready", () => TypedResults.Ok(new { status = "ready", host = "Cadence.Beacon.Portal" }))
    .AllowAnonymous();

app.MapGet("/status", () => TypedResults.Ok(new { service = "Cadence.Beacon.Portal", product = "beacon", isolation = "physical-public-edge" }))
    .AllowAnonymous();

app.MapBeaconParticipantEndpoints();

await app.RunAsync().ConfigureAwait(false);

/// <summary>
/// Host entry point type exposed for <c>WebApplicationFactory&lt;Program&gt;</c> perimeter tests.
/// </summary>
public partial class Program
{
    protected Program()
    {
    }
}
