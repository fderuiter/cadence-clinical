using System;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Signatures;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Core.GxP.Capabilities;

/// <summary>
/// Registers Core GxP 21 CFR Part 11 e-signature services, startup checks, and idempotent command dispatcher defaults.
/// </summary>
internal sealed class SignatureAndCommandCapabilityRegistrar : ICoreGxPCapabilityRegistrar
{
    public int Order => 400;

    public void RegisterServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IGxPSignatureKeyProvider>(sp =>
            new ConfiguredGxPSignatureKeyProvider(sp.GetService<IConfiguration>()));
        services.AddHostedService<GxPSignatureKeyStartupCheck>();
        services.TryAddSingleton<IGxPSignatureReceiptStore, InMemoryGxPSignatureReceiptStore>();
        services.TryAddSingleton<IGxPESignatureService, GxPESignatureService>();
        services.TryAddSingleton<GxPCommandIdempotencyStore>();
        services.TryAddScoped<IGxPCommandDispatcher, GxPCommandDispatcher>();
    }
}
