using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>
/// Blinded-safe randomization scheme and participant allocation service contract for Cadence Allocate.
/// </summary>
public interface IAllocateRandomizationService
{
    /// <summary>Registers a randomization scheme for a study.</summary>
    /// <param name="caller">Authenticated, tenant-scoped caller context.</param>
    /// <param name="request">Randomization scheme registration request.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Blinded-safe summary of the registered scheme.</returns>
    Task<RandomizationSchemeSummary> RegisterSchemeAsync(
        GxPCallerContext caller,
        RandomizationSchemeRegistration request,
        CancellationToken cancellationToken = default);

    /// <summary>Assigns a participant to a blinded randomization slot and returns an opaque receipt.</summary>
    /// <param name="caller">Authenticated, tenant-scoped caller context.</param>
    /// <param name="request">Randomization assignment request.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Blinded-safe randomization receipt exposing zero treatment arm information.</returns>
    Task<RandomizationReceipt> AssignParticipantAsync(
        GxPCallerContext caller,
        RandomizationAssignmentRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists blinded-safe allocation summaries for a study without disclosing treatment arms.</summary>
    /// <param name="tenantKey">Tenant scope identifier.</param>
    /// <param name="studyKey">Clinical study identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Ordered list of blinded allocation summaries.</returns>
    Task<IReadOnlyList<BlindedAllocationSummary>> ListBlindedAllocationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Governed emergency unblinding service contract requiring explicit <c>allocate.unblind.emergency</c> authority,
/// step-up verification, clinical justification, 21 CFR Part 11 e-signature, and Merkle audit logging.
/// </summary>
public interface IAllocateUnblindingService
{
    /// <summary>Executes an audited, e-signed emergency unblinding for a randomization allocation.</summary>
    /// <param name="caller">Authenticated, tenant-scoped caller context.</param>
    /// <param name="request">Emergency unblinding request containing step-up token, justification, and reason.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Signed and Merkle-audited emergency unblinding receipt.</returns>
    Task<EmergencyUnblindingReceipt> ExecuteEmergencyUnblindingAsync(
        GxPCallerContext caller,
        EmergencyUnblindingRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists an append-only restricted evidence record for a failed, unauthorized, or replayed
    /// emergency unblinding attempt with zero treatment disclosure.
    /// </summary>
    Task RecordFailedUnblindingAttemptAsync(
        GxPCallerContext caller,
        ClinicalStudyId studyKey,
        Guid? allocationId,
        string outcome,
        string failureDetail,
        string? rawStepUpToken,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Re-verifies current study restricted-evidence authority and returns the restricted unblinding
    /// evidence metadata referenced by an opaque safety/oversight notification.
    /// </summary>
    Task<RestrictedUnblindingEvidenceSummary> GetRestrictedUnblindingEvidenceAsync(
        GxPCallerContext caller,
        ClinicalStudyId studyKey,
        Guid unblindingEventId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Clinical supply kit custody lifecycle service contract for Cadence Allocate.
/// </summary>
public interface IAllocateSupplyCustodyService
{
    /// <summary>Records receipt of a clinical supply kit at a site.</summary>
    /// <param name="caller">Authenticated, tenant-scoped caller context.</param>
    /// <param name="request">Supply kit receipt request.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Updated kit custody summary.</returns>
    Task<SupplyKitCustodySummary> ReceiveKitAsync(
        GxPCallerContext caller,
        SupplyKitReceiptRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Dispenses an available clinical supply kit to a participant.</summary>
    /// <param name="caller">Authenticated, tenant-scoped caller context.</param>
    /// <param name="request">Supply kit dispense request.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Updated kit custody summary.</returns>
    Task<SupplyKitCustodySummary> DispenseKitAsync(
        GxPCallerContext caller,
        SupplyKitDispenseRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Reconciles a dispensed clinical supply kit with a mandatory reason for change.</summary>
    /// <param name="caller">Authenticated, tenant-scoped caller context.</param>
    /// <param name="tenantKey">Tenant scope identifier.</param>
    /// <param name="studyKey">Clinical study identifier.</param>
    /// <param name="kitId">Supply kit identifier.</param>
    /// <param name="reasonForChange">Mandatory 21 CFR Part 11 reconciliation reason.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Reconciled kit custody summary.</returns>
    Task<SupplyKitCustodySummary> ReconcileKitAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid kitId,
        string reasonForChange,
        CancellationToken cancellationToken = default);

    /// <summary>Lists clinical supply kit custody summaries for a study.</summary>
    /// <param name="tenantKey">Tenant scope identifier.</param>
    /// <param name="studyKey">Clinical study identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Ordered list of supply kit custody summaries.</returns>
    Task<IReadOnlyList<SupplyKitCustodySummary>> ListKitsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}
