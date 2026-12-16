using System;

using Cadence.Core.GxP.Audit;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Core.GxP.Capabilities;

/// <summary>
/// Registers Core GxP Merkle audit trail, consent disclosure audit, and fallback durable audit verifier defaults.
/// </summary>
internal sealed class MerkleAuditCapabilityRegistrar : ICoreGxPCapabilityRegistrar
{
    public int Order => 300;

    public void RegisterServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IGxPMerkleAuditService, InMemoryGxPMerkleAuditService>();
        services.TryAddSingleton(typeof(IGxPMerkleAuditService<>), typeof(InMemoryGxPMerkleAuditService<>));
        services.TryAddSingleton<IConsentDisclosureAuditService, ConsentDisclosureAuditService>();
        services.TryAddSingleton<IGxPDurableAuditVerifier, FallbackGxPDurableAuditVerifier>();
    }
}
