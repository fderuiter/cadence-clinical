using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Endpoints;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.TryAddSingleton<IClock>(SystemClock.Instance);
builder.Services.AddCadenceCoreGxP();
builder.Services.AddGxPBiometricLiveness();
builder.Services.AddBeaconComprehensionAttestation();
builder.Services.AddParticipantSignatureVerification(builder.Configuration, builder.Environment);

builder.Services.Configure<MediatedSigTokenUseStoreOptions>(
    builder.Configuration.GetSection(MediatedSigTokenUseStoreOptions.SectionName));
builder.Services.AddHttpClient(MediatedSigTokenUseStore.HttpClientName);
builder.Services.TryAddSingleton<MediatedSigTokenUseStore>();
builder.Services.TryAddSingleton<IDurableSigTokenUseStore>(sp => sp.GetRequiredService<MediatedSigTokenUseStore>());
builder.Services.TryAddSingleton<ISigTokenUseStore>(sp => sp.GetRequiredService<IDurableSigTokenUseStore>());
builder.Services.TryAddSingleton(sp => new SigTokenVerifier(
    sp.GetRequiredService<ISigTokenUseStore>(),
    sp.GetRequiredService<IClock>()));
builder.Services.AddHostedService<SigTokenUseStoreStartupCheck>();

builder.Services.TryAddSingleton<BeaconWorkflowStore>();
builder.Services.TryAddSingleton<IBeaconConsentService, BeaconConsentService>();
builder.Services.TryAddSingleton<IBeaconOfflineReplayService, BeaconOfflineReplayService>();

string signingSecret = builder.Configuration["BeaconPortal:ParticipantTokenSecret"]
    ?? "cadence-beacon-portal-participant-edge-signing-key-v1";
builder.Services.AddSingleton<IParticipantTokenValidator>(new HmacParticipantTokenValidator(signingSecret));
builder.Services.AddSingleton<IGxPScopeGuard, ParticipantPortalScopeGuard>();

WebApplication app = builder.Build();

app.UseMiddleware<ParticipantPortalPerimeterMiddleware>();
app.UseRateLimiter();

app.MapGet("/healthz/live", () => TypedResults.Ok(new { status = "live", host = "Cadence.Beacon.Portal" }))
    .AllowAnonymous();

app.MapGet("/healthz/ready", () => TypedResults.Ok(new { status = "ready", host = "Cadence.Beacon.Portal" }))
    .AllowAnonymous();

app.MapGet("/status", () => TypedResults.Ok(new { service = "Cadence.Beacon.Portal", product = "beacon", isolation = "physical-public-edge" }))
    .AllowAnonymous();

app.MapParticipantSignatureVerificationEndpoints();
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
