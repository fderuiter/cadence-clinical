using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Folio.Contracts;

namespace Cadence.Products.Folio.Subjects;

/// <summary>
/// Synchronizes Folio subject screening and lifecycle status transitions directly into Cadence Core's
/// canonical <see cref="IGxPEnrollmentService"/> so Core enrollment disposition and Assure lock readiness
/// stay aligned (1f920117, K-TRUTH-1).
/// </summary>
public sealed class FolioEnrollmentSyncService(IGxPEnrollmentService enrollmentService) : IFolioEnrollmentSyncService
{
    private readonly IGxPEnrollmentService _enrollmentService = enrollmentService ?? throw new ArgumentNullException(nameof(enrollmentService));

    /// <inheritdoc />
    public Task<GxPEnrollmentRecord> ScreenSubjectAsync(
        GxPCallerContext caller,
        FolioScreenSubjectRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        return _enrollmentService.ScreenAsync(
            caller,
            new GxPScreenEnrollmentRequest(
                request.TenantKey,
                request.StudyKey,
                request.SiteKey,
                request.ParticipantKey,
                request.SubjectCode,
                request.ReasonForChange,
                request.ScreenedAtUtc),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<GxPEnrollmentRecord> TransitionSubjectStatusAsync(
        GxPCallerContext caller,
        FolioTransitionSubjectStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        return _enrollmentService.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(
                request.TenantKey,
                request.EnrollmentId,
                request.TargetStatus,
                request.ReasonForChange,
                request.EffectiveAtUtc),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<GxPEnrollmentRecord>> ListEnrollmentsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default) =>
        _enrollmentService.ListByStudyAsync(tenantKey, studyKey, cancellationToken);
}
