using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Core.GxP.Execution;

/// <summary>
/// Fail-closed <see cref="IGxPEnrollmentService"/> registered on split-host <c>Cadence.Platform.Host</c>
/// deployments when <c>KERNEL_SERVICE_URL</c> is configured. Prevents silent split-brain fallback to
/// <c>core.enrollments</c> so <c>kernel.enrollments</c> remains the single canonical source of truth
/// across all topologies (K-TRUTH-1, ADR-PLATFORM-20270102-canonical-kernel-first-enrollment-authority).
/// </summary>
public sealed class RemoteKernelEnrollmentUnavailableService : IGxPEnrollmentService
{
    private const string UnavailableMessage =
        "Canonical enrollment authority resides in the Clinical Kernel (kernel.enrollments). "
        + "Split-host Platform.Host deployments with KERNEL_SERVICE_URL configured fail closed rather than "
        + "falling back to core.enrollments (ADR-PLATFORM-20270102-canonical-kernel-first-enrollment-authority).";

    /// <inheritdoc />
    public Task<GxPEnrollmentRecord> ScreenAsync(
        GxPCallerContext caller,
        GxPScreenEnrollmentRequest request,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(UnavailableMessage);

    /// <inheritdoc />
    public Task<GxPEnrollmentRecord> ChangeStatusAsync(
        GxPCallerContext caller,
        GxPChangeEnrollmentStatusRequest request,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(UnavailableMessage);

    /// <inheritdoc />
    public Task<GxPEnrollmentRecord?> GetAsync(
        ClinicalTenantId tenantId,
        Guid enrollmentId,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(UnavailableMessage);

    /// <inheritdoc />
    public Task<IReadOnlyList<GxPEnrollmentRecord>> ListByStudyAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(UnavailableMessage);

    /// <inheritdoc />
    public Task<int> CountScreeningEnrollmentsAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(UnavailableMessage);
}
