using System;
using System.Net.Http;
using System.Text.Json;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Platform.Host;
using Cadence.Security.DependencyInjection;
using Cadence.Telemetry;

using MassTransit;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddCadenceWebDefaults();
builder.Services.AddCadenceSecurity();
builder.Services.AddSingleton<IClock>(SystemClock.Instance);
builder.Services.AddCadenceCoreGxP();
builder.Services.AddCoreGxPDurableSignatureTokens(builder.Configuration);
builder.Services.AddCoreGxPDurableAudit(builder.Configuration);
builder.Services.AddPlatformHostDdfServices();
builder.Services.AddCadenceProductModules(builder.Configuration);

if (Uri.TryCreate(builder.Configuration["KERNEL_SERVICE_URL"], UriKind.Absolute, out Uri? kernelAddress)
    && kernelAddress.Scheme is "http" or "https" && kernelAddress.UserInfo.Length == 0)
{
    builder.Services.AddHttpClient<IGxPClinicalWriteLock, KernelClinicalWriteLock>(client => client.BaseAddress = kernelAddress)
        .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false })
        .AddGxPProductReadCallerHandler();
    builder.Services.AddHttpClient<IGxPKernelLockClient, KernelLockClient>(client => client.BaseAddress = kernelAddress)
        .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false })
        .AddGxPProductKernelCallerHandler();
}

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
});

bool enableKernelPersistence = builder.Configuration.GetValue("PlatformHost:EnableKernelPersistence", defaultValue: true);
string? configuredConnectionString = builder.Configuration.GetConnectionString("cadence")
    ?? builder.Configuration["POSTGRES_CONNECTION_STRING"];

string? resolvedPostgresConnectionString = null;
if (enableKernelPersistence && !string.IsNullOrWhiteSpace(configuredConnectionString))
{
    builder.Services.AddCadencePostgresOptions(builder.Configuration, builder.Environment);
    resolvedPostgresConnectionString = CadenceDatabaseExtensions.ResolvePostgresConnectionString(builder.Configuration, builder.Environment);
    builder.Services.AddPlatformHostKernelRuntime(resolvedPostgresConnectionString);
    builder.Services.Replace(ServiceDescriptor.Singleton<IGxPDurableAuditVerifier, PlatformDurableAuditVerifier>());

    CadenceMigrationOptions migrationOptions = builder.Configuration
        .GetSection(CadenceMigrationOptions.SectionName)
        .Get<CadenceMigrationOptions>() ?? new CadenceMigrationOptions();
    if (migrationOptions.MigrateOnStartup || migrationOptions.MigrateOnly)
    {
        string fencingConnectionString = resolvedPostgresConnectionString;
        builder.Services.AddHostedService(sp => new MultiSchemaFencingStartupService(
            fencingConnectionString,
            sp.GetRequiredService<ILogger<MultiSchemaFencingStartupService>>()));
    }
}

builder.Services.AddMassTransit(bus =>
{
    bus.ConfigureCadenceProductModules(builder.Services, builder.Configuration);
    bus.UsingInMemory((context, cfg) => cfg.ConfigureEndpoints(context));
});

IHealthChecksBuilder healthChecks = builder.Services.AddHealthChecks();
if (resolvedPostgresConnectionString is not null)
{
    healthChecks.AddCheck<KernelRecoveryEpochHealthCheck>(
        "kernel-recovery-epoch",
        tags: [CadenceTelemetryExtensions.ReadinessTag]);
    string readinessConnectionString = resolvedPostgresConnectionString;
    healthChecks.AddTypeActivatedCheck<MultiSchemaFencingHealthCheck>(
        "multi-schema-fencing-triggers",
        failureStatus: null,
        tags: [CadenceTelemetryExtensions.ReadinessTag],
        args: [readinessConnectionString]);
}

WebApplication app = builder.Build();
app.UseCadenceWebDefaults();
app.UseCadenceSecurity();
// Scope explicit ITenantScope binding strictly to mediated Beacon participant edge requests
// authenticated under the dedicated BeaconInternalEdge HMAC scheme; all other Platform.Host
// requests resolve tenant scope via CallerScope.TenantId(httpContext).
app.UseWhen(
    static context => context.Request.Path.StartsWithSegments(
        "/internal/v1/beacon/participant",
        StringComparison.OrdinalIgnoreCase),
    static branch => branch.Use(async (context, next) =>
    {
        bool isBeaconEdgeAuth = string.Equals(
            context.User.Identity?.AuthenticationType,
            "BeaconInternalEdge",
            StringComparison.Ordinal);
        string? tenantClaim = isBeaconEdgeAuth
            ? context.User.FindFirst("tenant_id")?.Value
            : null;
        ITenantScope? tenantScope = Guid.TryParse(tenantClaim, out Guid tenantGuid) && tenantGuid != Guid.Empty
            ? context.RequestServices.GetService<ITenantScope>()
            : null;
        using IDisposable? binding = tenantScope is not null
            ? tenantScope.Bind(tenantGuid)
            : null;
        await next(context).ConfigureAwait(false);
    }));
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
