using System;
using System.Text.Json;

using Cadence.Core.GxP.Capabilities;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Kernel.Time;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cadence.Platform.Host.Capabilities;

/// <summary>
/// Registers Core GxP defaults, durable Core stores (signature tokens, audit, authority),
/// DDF compilers, and canonical snake_case JSON serializer options on <c>Cadence.Platform.Host</c>.
/// </summary>
internal sealed class CoreGxPFoundationHostCapabilityRegistrar : ICoreGxPHostCapabilityRegistrar
{
    public int Order => 100;

    public void RegisterServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddSingleton<IClock>(SystemClock.Instance);
        services.AddCadenceCoreGxP();
        services.AddCoreGxPDurableSignatureTokens(configuration);
        services.AddCoreGxPDurableAudit(configuration);
        services.AddCoreGxPDurableAuthority(configuration);
        services.AddPlatformHostDdfServices();

        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
        });
    }
}
