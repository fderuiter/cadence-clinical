using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Assure.Contracts;

/// <summary>
/// Request to record a signed residual-risk disposition and determine release or reassessment status
/// (<c>bc-09-release-disposition</c>, <c>ASSU-FEAT-768</c> and <c>ASSU-FEAT-769</c>).
/// </summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="UseRevision">Assessed system or study milestone revision identifier.</param>
/// <param name="RiskLevel">Risk classification (<c>High</c>, <c>Medium</c>, or <c>Low</c>).</param>
/// <param name="ControlEvidenceSummary">Objective control evidence supporting residual-risk acceptance.</param>
/// <param name="ResidualRiskRationale">Documented QA rationale for residual-risk disposition.</param>
/// <param name="RequiredActivitiesSatisfied">True when all required assurance activities passed without skip or dispute.</param>
/// <param name="LinkedCapaIds">Optional CtQ/CAPA record identifiers reviewed as part of this disposition.</param>
/// <param name="LinkedKriEvaluationIds">Optional KRI evaluation identifiers reviewed as part of this disposition.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for the disposition decision.</param>
public sealed record ReleaseDispositionRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string UseRevision,
    string RiskLevel,
    string? ControlEvidenceSummary,
    string ResidualRiskRationale,
    bool RequiredActivitiesSatisfied,
    IReadOnlyList<Guid>? LinkedCapaIds,
    IReadOnlyList<Guid>? LinkedKriEvaluationIds,
    string ReasonForChange);

/// <summary>Summary of a persisted residual-risk release disposition decision.</summary>
public sealed record ReleaseDispositionSummary(
    Guid DispositionId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string UseRevision,
    string RiskLevel,
    string DispositionStatus,
    bool ReleaseApproved,
    int OpenBlockingCapaCount,
    int UnresolvedSevereKriCount,
    string? ControlEvidenceSummary,
    string ResidualRiskRationale,
    string? HoldOrPendingBasis,
    string ApproverDisplayName,
    string? SignatureReceiptId,
    string AuditBlockHash,
    DateTimeOffset DecidedAtUtc);

/// <summary>
/// Public contract for Cadence Assure residual-risk release disposition (<c>bc-09-release-disposition</c>).
/// </summary>
public interface IAssureReleaseDispositionService
{
    /// <summary>Records a signed residual-risk disposition and determines release or reassessment status.</summary>
    Task<ReleaseDispositionSummary> RecordDispositionAsync(
        GxPCallerContext caller,
        ReleaseDispositionRequest request,
        string signerDisplayName,
        CancellationToken cancellationToken = default) =>
        RecordDispositionAsync(caller, request, signerDisplayName, signatureTokenId: null, cancellationToken);

    /// <summary>Records a signed residual-risk disposition bound to an optional verified step-up signature token identifier.</summary>
    Task<ReleaseDispositionSummary> RecordDispositionAsync(
        GxPCallerContext caller,
        ReleaseDispositionRequest request,
        string signerDisplayName,
        string? signatureTokenId,
        CancellationToken cancellationToken = default);

    /// <summary>Lists recorded release dispositions for a study.</summary>
    Task<IReadOnlyList<ReleaseDispositionSummary>> ListDispositionsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}
