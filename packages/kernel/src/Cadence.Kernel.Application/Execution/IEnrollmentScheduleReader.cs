using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Application.Execution;

/// <summary>
/// Opens a tenant-bound read session for <c>GET /api/v1/kernel/enrollments/{enrollmentRef}/schedule</c> so enrollment,
/// site effectivities, study version summaries, and governing protocol artifacts execute over one leased connection
/// under Row-Level Security (ADR-2250, ADR-2475).
/// </summary>
public interface IEnrollmentScheduleReader
{
    /// <summary>Opens a read-only schedule session bound to <paramref name="tenant"/>.</summary>
    IEnrollmentScheduleReadSession OpenSession(TenantId tenant);
}

/// <summary>
/// Tenant-bound read session that holds at most one leased database connection across header and governing-version
/// queries for an enrollment schedule read.
/// </summary>
public interface IEnrollmentScheduleReadSession : IAsyncDisposable
{
    /// <summary>
    /// Reads the enrollment state, study-site code and country, effective site versions as of
    /// <paramref name="validAt"/> / <paramref name="knownAt"/>, and scalar protocol version summaries for the study
    /// without loading <c>ProtocolVersions.Content</c>, or returns <c>null</c> when the enrollment does not exist.
    /// </summary>
    Task<EnrollmentScheduleHeaderReadResult?> ReadHeaderAsync(
        EnrollmentId enrollmentId,
        DateTimeOffset validAt,
        DateTimeOffset knownAt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the governing version's <see cref="ProtocolDesign"/> content once alongside governed
    /// <c>protocol_element</c> lineage nodes and <c>form_version_snapshot</c> references on the open session lease.
    /// </summary>
    Task<EnrollmentScheduleGoverningReadResult> ReadGoverningAsync(
        ProtocolVersionId governingVersionId,
        ProtocolVersionSummary? governingSummary,
        IReadOnlyList<ProtocolVersionSummary> studyVersions,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Projected enrollment, site, effectivity, and study protocol version metadata loaded before visibility checks.
/// </summary>
/// <param name="Enrollment">Current enrollment state.</param>
/// <param name="SiteCode">Site code of the enrollment's study site, when resolved.</param>
/// <param name="Country">ISO 3166-1 alpha-2 country code of the enrollment's study site, when resolved.</param>
/// <param name="EffectiveVersions">Protocol versions effective at the study site, highest number first.</param>
/// <param name="StudyVersions">Scalar summaries of the study's protocol versions, newest first.</param>
public sealed record EnrollmentScheduleHeaderReadResult(
    EnrollmentState Enrollment,
    string? SiteCode,
    string? Country,
    IReadOnlyList<EffectiveVersion> EffectiveVersions,
    IReadOnlyList<ProtocolVersionSummary> StudyVersions);

/// <summary>
/// Governing protocol design, summary, governed element lineage nodes, and form snapshots read for an effective schedule.
/// </summary>
/// <param name="Summary">Scalar summary of the governing protocol version, when found.</param>
/// <param name="Design">Parsed <see cref="ProtocolDesign"/> of the governing version, when valid.</param>
/// <param name="GovernedElements">Governed <c>protocol_element</c> NodeRefs keyed by design element identifier.</param>
/// <param name="FormSnapshots">Published <c>form_version_snapshot</c> NodeRefs keyed by form identifier.</param>
public sealed record EnrollmentScheduleGoverningReadResult(
    ProtocolVersionSummary? Summary,
    ProtocolDesign? Design,
    IReadOnlyDictionary<string, NodeRef> GovernedElements,
    IReadOnlyDictionary<string, NodeRef> FormSnapshots);
