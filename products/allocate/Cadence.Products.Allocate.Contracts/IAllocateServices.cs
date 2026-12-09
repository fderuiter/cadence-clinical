using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>
/// Dedicated emergency unblinding vault contract enforcing explicit <c>allocate.unblind.emergency</c> authority,
/// single-use Part 11 attestation, fail-closed append-only attempt evidence, atomic 60-second opaque safety
/// notification commitment prior to disclosure, and authority-rechecked restricted evidence inspection.
/// </summary>
public interface IAllocateUnblindingVault
{
    /// <summary>
    /// Executes an audited, e-signed emergency unblinding against the unified governed allocation store.
    /// Commits immutable disclosure evidence and opaque safety notification duties prior to decrypting the treatment arm.
    /// </summary>
    /// <param name="caller">Authenticated, tenant-scoped human clinician context.</param>
    /// <param name="request">Emergency unblinding request containing attestation token, justification, and reason.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Signed and Merkle-audited emergency unblinding receipt.</returns>
    Task<EmergencyUnblindingReceipt> ExecuteEmergencyUnblindingAsync(
        GxPCallerContext caller,
        EmergencyUnblindingRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a failed, denied, or replayed emergency unblinding attempt into the append-only restricted evidence store.
    /// </summary>
    /// <param name="caller">Authenticated caller context (or anonymous fallback metadata when unavailable).</param>
    /// <param name="studyCode">Target study code when known.</param>
    /// <param name="allocationId">Target allocation identifier when known.</param>
    /// <param name="decision">Restricted attempt decision token (e.g. <c>DENIED_REPLAY</c>, <c>DENIED_AUTHORITY</c>).</param>
    /// <param name="failureReason">Sanitized failure reason containing zero treatment information.</param>
    /// <param name="attestationTokenId">Optional raw token identifier (hashed with SHA-256 before persistence).</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    Task RecordFailedAttemptAsync(
        GxPCallerContext caller,
        string? studyCode,
        Guid? allocationId,
        string decision,
        string failureReason,
        string? attestationTokenId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves restricted unblinding evidence for an oversight recipient after re-evaluating current study and oversight authority.
    /// </summary>
    /// <param name="caller">Authenticated oversight caller context.</param>
    /// <param name="unblindingEventId">Target unblinding event identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Restricted evidence projection containing zero treatment arm data, or null if not found.</returns>
    Task<RestrictedUnblindingEvidence?> GetRestrictedEvidenceAsync(
        GxPCallerContext caller,
        Guid unblindingEventId,
        CancellationToken cancellationToken = default);
}
