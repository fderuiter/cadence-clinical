using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Tenancy;

namespace Cadence.Platform.Host;

/// <summary>
/// Concrete <see cref="IGxPIdentityResidencyPort"/> adapter wired at the <c>Cadence.Platform.Host</c> composition root
/// (<c>K-XS-2</c>, <c>CORE-NFR-714</c>). Verifies the tenant's Kernel residency via <see cref="ITenantResidencyReader"/>
/// against the active <see cref="IdentitySealer"/> region without cross-schema SQL joins, failing closed on any unknown
/// tenant, residency mismatch, or lookup failure.
/// </summary>
public sealed class KernelIdentityResidencyPort(
    ITenantResidencyReader residencyReader,
    IdentitySealer sealer) : IGxPIdentityResidencyPort
{
    public async Task<GxPResidencyCheckResult> EnsureResidencyAsync(
        ClinicalTenantId tenantId,
        CancellationToken cancellationToken)
    {
        if (tenantId.Value == Guid.Empty)
        {
            return GxPResidencyCheckResult.Denied(
                "Tenant identifier is empty; residency cannot be verified.",
                vaultRegion: sealer.Region);
        }

        try
        {
            TenantResidency? residency = await residencyReader
                .FindAsync(new TenantId(tenantId.Value), cancellationToken)
                .ConfigureAwait(false);
            if (residency is null)
            {
                return GxPResidencyCheckResult.Denied(
                    "Tenant residency could not be verified in the Clinical Kernel.",
                    vaultRegion: sealer.Region);
            }

            if (!sealer.Serves(residency.Region))
            {
                return GxPResidencyCheckResult.Denied(
                    $"Tenant data residency '{residency.Region}' does not match this deployment's vault region '{sealer.Region ?? "unassigned"}'.",
                    tenantResidency: residency.Region,
                    vaultRegion: sealer.Region);
            }

            return GxPResidencyCheckResult.Allowed(residency.Region, sealer.Region);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return GxPResidencyCheckResult.Denied(
                "Tenant residency verification failed; PII processing is blocked fail-closed.",
                vaultRegion: sealer.Region);
        }
    }
}
