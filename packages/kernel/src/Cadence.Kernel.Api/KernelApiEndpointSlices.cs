using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>Endpoint slice for core kernel read endpoints.</summary>
internal sealed class KernelReadsEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Core;

    public int Order => 10;

    public void Map(RouteGroupBuilder group) => group.MapKernelReads();
}

/// <summary>Endpoint slice for study import endpoints.</summary>
internal sealed class KernelStudyImportsEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Core;

    public int Order => 20;

    public void Map(RouteGroupBuilder group) => group.MapKernelStudyImports();
}

/// <summary>Endpoint slice for tenant-scoped terminology package import and lookup endpoints.</summary>
internal sealed class KernelTerminologyEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Core;

    public int Order => 25;

    public void Map(RouteGroupBuilder group) => group.MapKernelTerminology();
}

/// <summary>Endpoint slice for tenant entitlement and subscription endpoints.</summary>
internal sealed class KernelEntitlementsEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Core;

    public int Order => 30;

    public void Map(RouteGroupBuilder group) => group.MapKernelEntitlements();
}

/// <summary>Endpoint slice for protocol governance endpoints.</summary>
internal sealed class KernelProtocolGovernanceEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Governance;

    public int Order => 100;

    public void Map(RouteGroupBuilder group) => group.MapKernelProtocolGovernance();
}

/// <summary>Endpoint slice for observation endpoints.</summary>
internal sealed class KernelObservationsEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Observations;

    public int Order => 200;

    public void Map(RouteGroupBuilder group) => group.MapKernelObservations();
}

/// <summary>Endpoint slice for clinical execution endpoints.</summary>
internal sealed class KernelExecutionEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Observations;

    public int Order => 210;

    public void Map(RouteGroupBuilder group) => group.MapKernelExecution();
}

/// <summary>Endpoint slice for scope lock and lock certificate endpoints.</summary>
internal sealed class KernelLocksEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Locks;

    public int Order => 300;

    public void Map(RouteGroupBuilder group) => group.MapKernelLocks();
}

/// <summary>Endpoint slice for governed AI proposal endpoints.</summary>
internal sealed class KernelProposalsEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Proposals;

    public int Order => 400;

    public void Map(RouteGroupBuilder group) => group.MapKernelProposals();
}

/// <summary>Endpoint slice for standards and validation findings endpoints.</summary>
internal sealed class KernelValidationEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Validation;

    public int Order => 500;

    public void Map(RouteGroupBuilder group) => group.MapKernelValidation();
}

/// <summary>Endpoint slice for audited rule-pack drafting endpoints.</summary>
internal sealed class KernelValidationRulePacksEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Validation;

    public int Order => 505;

    public void Map(RouteGroupBuilder group) => group.MapKernelValidationRulePacks();
}

/// <summary>Endpoint slice for work-queue endpoints.</summary>
internal sealed class KernelWorkQueuesEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Validation;

    public int Order => 510;

    public void Map(RouteGroupBuilder group) => group.MapKernelWorkQueues();
}

/// <summary>Endpoint slice for trust, audit, and attestation endpoints.</summary>
internal sealed class KernelTrustEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Trust;

    public int Order => 600;

    public void Map(RouteGroupBuilder group) => group.MapKernelTrust();
}

/// <summary>Endpoint slice for patient identity stewardship endpoints.</summary>
internal sealed class KernelPatientIdentityEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Identity;

    public int Order => 700;

    public void Map(RouteGroupBuilder group) => group.MapKernelPatientIdentity();
}

/// <summary>Endpoint slice for IdentityVault endpoints.</summary>
internal sealed class KernelIdentityVaultEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Identity;

    public int Order => 710;

    public void Map(RouteGroupBuilder group) => group.MapKernelIdentityVault();
}
