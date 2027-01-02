using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Execution;

/// <summary>
/// Read-only projection of a canonical Clinical Kernel <c>kernel.enrollments</c> row joined with its
/// <c>kernel.study_sites</c> link to expose <see cref="SiteId"/> alongside <see cref="StudySiteId"/> (K-TRUTH-1, K-XS-2).
/// </summary>
/// <param name="EnrollmentId">Canonical enrollment identifier.</param>
/// <param name="TenantId">Owning tenant identifier.</param>
/// <param name="StudyId">Owning study identifier.</param>
/// <param name="SiteId">Underlying clinical site identifier from <c>kernel.study_sites</c>.</param>
/// <param name="StudySiteId">Study-site association identifier.</param>
/// <param name="ParticipantId">Pseudonymous participant identifier.</param>
/// <param name="SubjectCode">Study-scoped subject code.</param>
/// <param name="Status">Current lifecycle disposition.</param>
/// <param name="EnrollmentNumber">Gap-free study enrollment number assigned upon entering <see cref="EnrollmentStatus.Enrolled"/>.</param>
/// <param name="StatusSince">Effective UTC timestamp of the current status.</param>
/// <param name="ContentHash">Canonical content hash of the enrollment's current state.</param>
/// <param name="VersionIndex">Optimistic concurrency revision counter.</param>
public sealed record KernelEnrollmentReadModel(
    EnrollmentId EnrollmentId,
    TenantId TenantId,
    StudyId StudyId,
    SiteId SiteId,
    StudySiteId StudySiteId,
    ParticipantId ParticipantId,
    SubjectCode SubjectCode,
    EnrollmentStatus Status,
    int? EnrollmentNumber,
    DateTimeOffset StatusSince,
    string ContentHash,
    long VersionIndex);

/// <summary>
/// Read-only access to canonical Clinical Kernel enrollments under tenant Row-Level Security (K-TRUTH-1, K-XS-2).
/// Callers outside the Kernel depend on this port rather than querying <c>kernel.enrollments</c> directly.
/// </summary>
public interface IKernelEnrollmentReader
{
    /// <summary>Retrieves a single tenant-scoped enrollment by identifier, or <see langword="null"/> when absent.</summary>
    /// <param name="tenant">Owning tenant identifier.</param>
    /// <param name="enrollmentId">Canonical enrollment identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<KernelEnrollmentReadModel?> GetAsync(
        TenantId tenant,
        EnrollmentId enrollmentId,
        CancellationToken cancellationToken = default);

    /// <summary>Lists all enrollments for <paramref name="studyId"/> in <paramref name="tenant"/>.</summary>
    /// <param name="tenant">Owning tenant identifier.</param>
    /// <param name="studyId">Owning study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<KernelEnrollmentReadModel>> ListByStudyAsync(
        TenantId tenant,
        StudyId studyId,
        CancellationToken cancellationToken = default);

    /// <summary>Counts enrollments currently in <see cref="EnrollmentStatus.Screening"/> for <paramref name="studyId"/>.</summary>
    /// <param name="tenant">Owning tenant identifier.</param>
    /// <param name="studyId">Owning study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<int> CountScreeningEnrollmentsAsync(
        TenantId tenant,
        StudyId studyId,
        CancellationToken cancellationToken = default);
}
