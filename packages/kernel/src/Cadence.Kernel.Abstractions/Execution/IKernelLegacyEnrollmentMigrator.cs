using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Execution;

/// <summary>
/// Read-only snapshot of a legacy <c>core.enrollments</c> row staged for idempotent migration into
/// <c>kernel.enrollments</c> without cross-schema SQL joins (<c>K-TRUTH-1</c>, <c>PLAT-UNIQUE-001</c>).
/// </summary>
public sealed record LegacyEnrollmentMigrationRecord(
    Guid EnrollmentId,
    Guid TenantId,
    Guid StudyId,
    Guid SiteId,
    Guid ParticipantId,
    string SubjectCode,
    EnrollmentStatus Status,
    int? EnrollmentNumber,
    DateTimeOffset StatusSinceUtc,
    DateTime CreatedAtUtc,
    string CreatedBy,
    string ReasonForChange);

/// <summary>
/// Idempotent persistence port that migrates legacy <c>core.enrollments</c> rows into canonical
/// <c>kernel.enrollments</c> under forced Tenant RLS (<c>ADR-2250</c>) while preserving original identifiers,
/// subject codes, immutable enrollment numbers (ADR 2026-07-30), and bitemporal status history.
/// </summary>
public interface IKernelLegacyEnrollmentMigrator
{
    /// <summary>
    /// Lists all tenant identifiers through the Kernel tenant directory function (<c>ADR-2250</c> rule 3)
    /// so host startup backfill visits each tenant in isolation.
    /// </summary>
    Task<IReadOnlyList<TenantId>> ListTenantsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Migrates unmigrated legacy enrollment records for <paramref name="tenant"/> into <c>kernel.participants</c>,
    /// <c>kernel.enrollments</c>, and <c>kernel.enrollment_status_periods</c>, returning the count of rows migrated.
    /// </summary>
    Task<int> MigrateTenantEnrollmentsAsync(
        TenantId tenant,
        IReadOnlyList<LegacyEnrollmentMigrationRecord> records,
        CancellationToken cancellationToken = default);
}
