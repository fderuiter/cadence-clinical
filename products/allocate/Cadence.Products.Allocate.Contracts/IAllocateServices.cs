using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>
/// Dedicated emergency unblinding vault contract enforcing explicit <c>allocate.unblind.emergency</c> authority,
/// human-only clinician identity (blocking blanket admins and ordinary product service identities),
/// single-use 21 CFR Part 11 attestation, fail-closed append-only restricted evidence (including failed/replayed
/// attempts), atomic 60-second opaque-reference safety notification commitment before decryption, and
/// oversight re-authorization before reading restricted evidence.
/// </summary>
public interface IAllocateUnblindingVault
{
    /// <summary>Executes an audited, e-signed emergency unblinding for a governed randomization allocation.</summary>
    /// <param name="caller">Authenticated, tenant-scoped human caller context.</param>
    /// <param name="request">Emergency unblinding request containing attestation token, justification, and reason.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Signed and Merkle-audited emergency unblinding receipt.</returns>
    Task<EmergencyUnblindingReceipt> ExecuteEmergencyUnblindingAsync(
        GxPCallerContext caller,
        EmergencyUnblindingRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a failed, unauthorized, or replayed emergency unblinding attempt in append-only restricted evidence
    /// with zero treatment disclosure.
    /// </summary>
    Task RecordFailedAttemptAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid allocationId,
        string outcome,
        string failureCode,
        string? presentedAttestationToken,
        string? clinicalJustification,
        string? policyVersion,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves restricted unblinding evidence after re-evaluating current study and oversight authority (bc-04 #5).
    /// </summary>
    Task<RestrictedUnblindingEvidence?> GetRestrictedEvidenceAsync(
        GxPCallerContext caller,
        Guid unblindingEventId,
        CancellationToken cancellationToken = default);
}
