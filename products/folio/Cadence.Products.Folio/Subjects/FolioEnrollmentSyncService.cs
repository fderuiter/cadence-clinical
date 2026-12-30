using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.ESource;

namespace Cadence.Products.Folio.Subjects;

/// <summary>
/// Synchronizes Folio subject screening and lifecycle status transitions directly into Cadence Core's
/// canonical <see cref="IGxPEnrollmentService"/> so Core enrollment disposition and Assure lock readiness
/// stay aligned (1f920117, K-TRUTH-1).
/// </summary>
public sealed class FolioEnrollmentSyncService(
    IGxPEnrollmentService enrollmentService,
    IGxPClinicalWriteLock? writeLock = null) : IFolioEnrollmentSyncService
{
    private readonly IGxPEnrollmentService _enrollmentService = enrollmentService ?? throw new ArgumentNullException(nameof(enrollmentService));
    private readonly IGxPClinicalWriteLock? _writeLock = writeLock;

    /// <inheritdoc />
    public async Task<GxPEnrollmentRecord> ScreenSubjectAsync(
        GxPCallerContext caller,
        FolioScreenSubjectRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        if (_writeLock is not null
            && !await _writeLock.IsWritableAsync(
                request.StudyKey.ToString(),
                request.SiteKey.ToString(),
                request.SubjectCode,
                enrollmentId: null,
                cancellationToken).ConfigureAwait(false))
        {
            throw new FolioClinicalScopeLockedException(
                $"Write refused ({GxPClinicalScopeLockedException.LockActiveCode}): clinical scope for study '{request.StudyKey}' site '{request.SiteKey}' is locked.");
        }

        return await _enrollmentService.ScreenAsync(
            caller,
            new GxPScreenEnrollmentRequest(
                request.TenantKey,
                request.StudyKey,
                request.SiteKey,
                request.ParticipantKey,
                request.SubjectCode,
                request.ReasonForChange,
                request.ScreenedAtUtc),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<GxPEnrollmentRecord> TransitionSubjectStatusAsync(
        GxPCallerContext caller,
        FolioTransitionSubjectStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        if (_writeLock is not null)
        {
            GxPEnrollmentRecord? existing = await _enrollmentService
                .GetAsync(request.TenantKey, request.EnrollmentId, cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null
                && !await _writeLock.IsWritableAsync(
                    existing.StudyId.ToString(),
                    existing.SiteId.ToString(),
                    existing.SubjectCode,
                    existing.EnrollmentId,
                    cancellationToken).ConfigureAwait(false))
            {
                throw new FolioClinicalScopeLockedException(
                    $"Write refused ({GxPClinicalScopeLockedException.LockActiveCode}): clinical scope for study '{existing.StudyId}' enrollment '{existing.EnrollmentId:D}' is locked.");
            }
        }

        return await _enrollmentService.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(
                request.TenantKey,
                request.EnrollmentId,
                request.TargetStatus,
                request.ReasonForChange,
                request.EffectiveAtUtc),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<GxPEnrollmentRecord>> ListEnrollmentsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default) =>
        _enrollmentService.ListByStudyAsync(tenantKey, studyKey, cancellationToken);
}
