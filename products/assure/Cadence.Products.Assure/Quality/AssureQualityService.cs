using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Assure.Contracts;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Scoped facade implementing <see cref="IAssureQualityService"/> by delegating to cohesive
/// CtQ/CAPA, Core lock-governance, and inspection-binder services.
/// </summary>
public sealed class AssureQualityService(
    IAssureCtqCapaService ctqCapaService,
    IAssureLockGovernanceService lockGovernanceService,
    IAssureInspectionBinderService inspectionBinderService) : IAssureQualityService
{
    private readonly IAssureCtqCapaService _ctqCapaService = ctqCapaService ?? throw new ArgumentNullException(nameof(ctqCapaService));
    private readonly IAssureLockGovernanceService _lockGovernanceService = lockGovernanceService ?? throw new ArgumentNullException(nameof(lockGovernanceService));
    private readonly IAssureInspectionBinderService _inspectionBinderService = inspectionBinderService ?? throw new ArgumentNullException(nameof(inspectionBinderService));

    /// <inheritdoc />
    public Task<CtqFactorSummary> RegisterCtqFactorAsync(
        GxPCallerContext caller,
        CtqFactorRegistration request,
        CancellationToken cancellationToken = default) =>
        _ctqCapaService.RegisterCtqFactorAsync(caller, request, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CtqFactorSummary>> ListCtqFactorsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default) =>
        _ctqCapaService.ListCtqFactorsAsync(tenantKey, studyKey, cancellationToken);

    /// <inheritdoc />
    public Task<AssureCapaSummary> OpenCapaAsync(
        GxPCallerContext caller,
        AssureCapaRequest request,
        CancellationToken cancellationToken = default) =>
        _ctqCapaService.OpenCapaAsync(caller, request, cancellationToken);

    /// <inheritdoc />
    public Task<AssureCapaSummary> CloseCapaAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid capaId,
        string resolutionReason,
        CancellationToken cancellationToken = default) =>
        _ctqCapaService.CloseCapaAsync(caller, tenantKey, studyKey, capaId, resolutionReason, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<AssureCapaSummary>> ListCapasAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default) =>
        _ctqCapaService.ListCapasAsync(tenantKey, studyKey, cancellationToken);

    /// <inheritdoc />
    public Task<LockReadinessSnapshot> EvaluateLockReadinessAsync(
        GxPCallerContext caller,
        LockReadinessRequest request,
        CancellationToken cancellationToken = default) =>
        _lockGovernanceService.EvaluateLockReadinessAsync(caller, request, cancellationToken);

    /// <inheritdoc />
    public Task<StudyLockEnforcementResult> LockStudyAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        string? sigToken = null,
        string? idempotencyKey = null,
        string? signatureTokenId = null,
        CancellationToken cancellationToken = default) =>
        _lockGovernanceService.LockStudyAsync(
            caller, tenantKey, studyKey, signerDisplayName, reasonForChange, sigToken, idempotencyKey, signatureTokenId, cancellationToken);

    /// <inheritdoc />
    public Task<StudyLockEnforcementResult> CheckStudyWriteAllowedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default) =>
        _lockGovernanceService.CheckStudyWriteAllowedAsync(tenantKey, studyKey, cancellationToken);

    /// <inheritdoc />
    public Task<InspectionEvidenceBinder> AssembleInspectionBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        CancellationToken cancellationToken = default) =>
        _inspectionBinderService.AssembleInspectionBinderAsync(
            caller, tenantKey, studyKey, signerDisplayName, reasonForChange, cancellationToken);
}
