using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>
/// Dedicated emergency unblinding vault contract enforcing explicit <c>allocate.unblind.emergency</c> clinician authority,
/// single-use 21 CFR Part 11 attestation, fail-closed restricted evidence for both granted and failed/replayed attempts,
/// atomic 60-second opaque safety-notification commitment before disclosure, and oversight evidence re-authorization.
/// </summary>
public interface IAllocateUnblindingVault
{
    /// <summary>Executes an audited, e-signed emergency unblinding against the unified governed allocation store.</summary>
    /// <param name="caller">Authenticated, tenant-scoped clinician caller context.</param>
    /// <param name="request">Emergency unblinding request containing attestation, justification, approvals, and reason.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Signed and Merkle-audited emergency unblinding receipt.</returns>
    Task<EmergencyUnblindingReceipt> ExecuteEmergencyUnblindingAsync(
        GxPCallerContext caller,
        EmergencyUnblindingRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves restricted governance evidence for an emergency unblinding event after re-evaluating
    /// current study and oversight authority.
    /// </summary>
    /// <param name="caller">Authenticated, tenant-scoped oversight caller context.</param>
    /// <param name="unblindingEventId">Target emergency unblinding event identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Restricted evidence projection, or <see langword="null"/> if not found.</returns>
    Task<RestrictedUnblindingEvidence?> GetRestrictedEvidenceAsync(
        GxPCallerContext caller,
        Guid unblindingEventId,
        CancellationToken cancellationToken = default);
}
