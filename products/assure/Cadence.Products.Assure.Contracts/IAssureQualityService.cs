using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Assure.Contracts;

/// <summary>
/// Public contract for Cadence Assure ICH E6(R3) CtQ tracking, CAPA governance, live DB lock readiness,
/// study lock enforcement, and Merkle-verified regulatory inspection evidence binders.
/// </summary>
public interface IAssureQualityService
{
    /// <summary>Registers a new ICH E6(R3) Critical-to-Quality factor for a study.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">CtQ factor registration details.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<CtqFactorSummary> RegisterCtqFactorAsync(
        GxPCallerContext caller,
        CtqFactorRegistration request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists registered CtQ factors for the specified tenant and study.</summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<CtqFactorSummary>> ListCtqFactorsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);

    /// <summary>Opens a CAPA record linked to an existing CtQ factor.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">CAPA creation request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<AssureCapaSummary> OpenCapaAsync(
        GxPCallerContext caller,
        AssureCapaRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Closes an open CAPA record with mandatory reason for change.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="capaId">Identifier of the CAPA record to close.</param>
    /// <param name="resolutionReason">Mandatory 21 CFR Part 11 resolution reason.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<AssureCapaSummary> CloseCapaAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid capaId,
        string resolutionReason,
        CancellationToken cancellationToken = default);

    /// <summary>Lists CAPA records for the specified tenant and study.</summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<AssureCapaSummary>> ListCapasAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);

    /// <summary>Evaluates live database lock readiness score and active blockers for a study.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Live lock-readiness metrics request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<LockReadinessSnapshot> EvaluateLockReadinessAsync(
        GxPCallerContext caller,
        LockReadinessRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Enforces Core study database lock after verifying readiness and binding a 21 CFR Part 11 e-signature.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="signerDisplayName">Printed name of the lock approver.</param>
    /// <param name="reasonForChange">Mandatory 21 CFR Part 11 reason for study lock.</param>
    /// <param name="sigToken">Optional caller single-use <c>X-Sig-Token</c> forwarded to Core's <c>ApplyLock</c>.</param>
    /// <param name="idempotencyKey">Optional command idempotency key forwarded to Core's <c>ApplyLock</c>.</param>
    /// <param name="signatureTokenId">Optional verified step-up <c>X-Sig-Token</c> <c>jti</c> bound to the Part 11 signature receipt.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<StudyLockEnforcementResult> LockStudyAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        string? sigToken = null,
        string? idempotencyKey = null,
        string? signatureTokenId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Evaluates whether a write operation is permitted for the specified study, returning <c>LOCK_ACTIVE</c> when locked.</summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<StudyLockEnforcementResult> CheckStudyWriteAllowedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);

    /// <summary>Assembles a Merkle-verified and e-signed regulatory inspection evidence binder for the study.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="signerDisplayName">Printed name of the QA signer.</param>
    /// <param name="reasonForChange">Mandatory 21 CFR Part 11 reason for binder assembly.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<InspectionEvidenceBinder> AssembleInspectionBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        CancellationToken cancellationToken = default);
}
