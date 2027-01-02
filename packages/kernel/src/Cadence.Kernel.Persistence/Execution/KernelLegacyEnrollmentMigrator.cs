using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

using Npgsql;

namespace Cadence.Kernel.Persistence.Execution;

/// <summary>
/// Tenant-RLS implementation of <see cref="IKernelLegacyEnrollmentMigrator"/> that idempotently replays legacy
/// <c>core.enrollments</c> records into <c>kernel.participants</c>, <c>kernel.enrollments</c>, and
/// <c>kernel.enrollment_status_periods</c> while honoring <c>trg_enrollments_lifecycle</c>, <c>K-TIME-1</c>,
/// <c>K-TIME-2</c>, and immutable enrollment numbering (ADR 2026-07-30).
/// </summary>
internal sealed class KernelLegacyEnrollmentMigrator(
    KernelTenantDbContextFactory contexts,
    IClock clock,
    ILogger<KernelLegacyEnrollmentMigrator> logger) : IKernelLegacyEnrollmentMigrator
{
    private const string MigrationActorFallback = "svc:core-enrollment-migration";
    private const string MigrationReasonFallback = "Migrated legacy core.enrollments record to canonical kernel.enrollments.";

    public Task<IReadOnlyList<TenantId>> ListTenantsAsync(CancellationToken cancellationToken = default) =>
        contexts.ListTenantsAsync(cancellationToken);

    public async Task<int> MigrateTenantEnrollmentsAsync(
        TenantId tenant,
        IReadOnlyList<LegacyEnrollmentMigrationRecord> records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);
        if (records.Count == 0)
        {
            return 0;
        }

        await using KernelDbContext db = contexts.Create(tenant);

        HashSet<Guid> existingIds = (await db.Enrollments.AsNoTracking()
            .IgnoreAutoIncludes()
            .Where(e => e.TenantId == tenant)
            .Select(e => e.Id.Value)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToHashSet();

        HashSet<(Guid StudyId, string SubjectCode)> existingSubjectCodes = (await db.Enrollments.AsNoTracking()
            .IgnoreAutoIncludes()
            .Where(e => e.TenantId == tenant)
            .Select(e => new { StudyId = e.StudyId.Value, e.SubjectCode })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .Select(x => (x.StudyId, x.SubjectCode.Value.ToUpperInvariant()))
            .ToHashSet();

        var studySites = await db.StudySites.AsNoTracking()
            .Where(ss => ss.TenantId == tenant)
            .Select(ss => new { StudySiteId = ss.Id.Value, StudyId = ss.StudyId.Value, SiteId = ss.SiteId.Value })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var byStudyAndSite = new Dictionary<(Guid StudyId, Guid SiteId), Guid>();
        var byStudyAndStudySiteId = new Dictionary<(Guid StudyId, Guid StudySiteId), Guid>();
        foreach (var ss in studySites)
        {
            byStudyAndSite[(ss.StudyId, ss.SiteId)] = ss.StudySiteId;
            byStudyAndStudySiteId[(ss.StudyId, ss.StudySiteId)] = ss.StudySiteId;
        }

        int migrated = 0;
        DateTimeOffset recordedAt = clock.UtcNow;

        foreach (LegacyEnrollmentMigrationRecord record in records
            .OrderBy(static r => r.EnrollmentNumber ?? int.MaxValue)
            .ThenBy(static r => r.StatusSinceUtc))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (record.TenantId != tenant.Value || existingIds.Contains(record.EnrollmentId))
            {
                continue;
            }

            if (!SubjectCode.TryFrom(record.SubjectCode?.Trim() ?? string.Empty, out SubjectCode subjectCode))
            {
                logger.LogWarning(
                    "Skipping legacy enrollment {EnrollmentId} for tenant {TenantId}: invalid subject code.",
                    record.EnrollmentId,
                    tenant.Value);
                continue;
            }

            string normalizedSubject = subjectCode.Value.ToUpperInvariant();
            if (existingSubjectCodes.Contains((record.StudyId, normalizedSubject)))
            {
                continue;
            }

            if (!byStudyAndSite.TryGetValue((record.StudyId, record.SiteId), out Guid studySiteId)
                && !byStudyAndStudySiteId.TryGetValue((record.StudyId, record.SiteId), out studySiteId))
            {
                logger.LogWarning(
                    "Skipping legacy enrollment {EnrollmentId} for tenant {TenantId}: study site ({StudyId}, {SiteId}) not found in kernel.study_sites.",
                    record.EnrollmentId,
                    tenant.Value,
                    record.StudyId,
                    record.SiteId);
                continue;
            }

            if (record.Status == EnrollmentStatus.Withdrawn)
            {
                logger.LogWarning(
                    "Skipping legacy Withdrawn enrollment {EnrollmentId} for tenant {TenantId}: kernel.enrollments requires a signed withdrawal attestation.",
                    record.EnrollmentId,
                    tenant.Value);
                continue;
            }

            if (RequiresEnrollmentNumber(record.Status) && (record.EnrollmentNumber is null || record.EnrollmentNumber <= 0))
            {
                logger.LogWarning(
                    "Skipping legacy enrollment {EnrollmentId} for tenant {TenantId}: status {Status} requires a positive enrollment_number.",
                    record.EnrollmentId,
                    tenant.Value,
                    record.Status);
                continue;
            }

            bool inserted = await MigrateSingleEnrollmentAsync(
                db,
                tenant.Value,
                studySiteId,
                subjectCode.Value,
                record,
                recordedAt,
                cancellationToken).ConfigureAwait(false);

            if (inserted)
            {
                existingIds.Add(record.EnrollmentId);
                existingSubjectCodes.Add((record.StudyId, normalizedSubject));
                migrated++;
            }
        }

        return migrated;
    }

    private async Task<bool> MigrateSingleEnrollmentAsync(
        KernelDbContext db,
        Guid tenantId,
        Guid studySiteId,
        string subjectCode,
        LegacyEnrollmentMigrationRecord record,
        DateTimeOffset recordedAt,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<EnrollmentStatus> steps = BuildTransitionChain(record.Status);
        DateTime createdAt = record.CreatedAtUtc.Kind == DateTimeKind.Utc
            ? record.CreatedAtUtc
            : DateTime.SpecifyKind(record.CreatedAtUtc, DateTimeKind.Utc);
        string createdBy = string.IsNullOrWhiteSpace(record.CreatedBy) ? MigrationActorFallback : record.CreatedBy.Trim();
        string reason = string.IsNullOrWhiteSpace(record.ReasonForChange) ? MigrationReasonFallback : record.ReasonForChange.Trim();

        DateTimeOffset[] stepTimestamps = new DateTimeOffset[steps.Count];
        for (int i = 0; i < steps.Count; i++)
        {
            int offsetMs = steps.Count - 1 - i;
            stepTimestamps[i] = record.StatusSinceUtc.AddMilliseconds(-offsetMs);
        }

        try
        {
            await using IDbContextTransaction tx = await db.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO kernel.participants
                    (id, tenant_id, created_at, created_by, reason_for_change, version_index)
                VALUES
                    ({record.ParticipantId}, {tenantId}, {createdAt}, {createdBy}, {reason}, {1L})
                ON CONFLICT (id) DO NOTHING
                """,
                cancellationToken).ConfigureAwait(false);

            // Step 0: insert in Screening with NULL enrollment_number so trg_enrollments_lifecycle validates cleanly.
            DateTimeOffset initialTimestamp = stepTimestamps[0];
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO kernel.enrollments
                    (id, tenant_id, participant_id, study_id, study_site_id, subject_code,
                     status, status_since, enrollment_number, created_at, created_by, reason_for_change, version_index)
                VALUES
                    ({record.EnrollmentId}, {tenantId}, {record.ParticipantId}, {record.StudyId}, {studySiteId}, {subjectCode},
                     {"Screening"}, {initialTimestamp}, {(int?)null}, {createdAt}, {createdBy}, {reason}, {1L})
                """,
                cancellationToken).ConfigureAwait(false);

            // Replay subsequent transitions along the valid state machine, preserving immutable EnrollmentNumber.
            int? currentNumber = null;
            for (int i = 1; i < steps.Count; i++)
            {
                EnrollmentStatus stepStatus = steps[i];
                if (stepStatus == EnrollmentStatus.Enrolled)
                {
                    currentNumber = record.EnrollmentNumber;
                }

                string statusText = stepStatus.ToString();
                DateTimeOffset stepTime = stepTimestamps[i];
                long versionIndex = i + 1L;
                await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE kernel.enrollments
                    SET status = {statusText},
                        status_since = {stepTime},
                        enrollment_number = {currentNumber},
                        version_index = {versionIndex}
                    WHERE tenant_id = {tenantId}
                      AND id = {record.EnrollmentId}
                    """,
                    cancellationToken).ConfigureAwait(false);
            }

            // Insert contiguous non-overlapping bitemporal status periods matching the replayed history.
            for (int i = 0; i < steps.Count; i++)
            {
                Guid periodId = Guid.CreateVersion7();
                string statusText = steps[i].ToString();
                DateTimeOffset validStart = stepTimestamps[i];
                DateTimeOffset? validEnd = i + 1 < steps.Count ? stepTimestamps[i + 1] : null;
                await db.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO kernel.enrollment_status_periods
                        (id, tenant_id, enrollment_id, participant_id, study_site_id, status, valid_period, recorded_period)
                    VALUES
                        ({periodId}, {tenantId}, {record.EnrollmentId}, {record.ParticipantId}, {studySiteId}, {statusText},
                         tstzrange({validStart}, {validEnd}, '[)'),
                         tstzrange({recordedAt}, {(DateTimeOffset?)null}, '[)'))
                    """,
                    cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            logger.LogInformation(
                ex,
                "Legacy enrollment {EnrollmentId} for tenant {TenantId} already migrated concurrently; skipping.",
                record.EnrollmentId,
                tenantId);
            return false;
        }
    }

    private static bool RequiresEnrollmentNumber(EnrollmentStatus status) =>
        status is EnrollmentStatus.Enrolled
            or EnrollmentStatus.Randomized
            or EnrollmentStatus.Active
            or EnrollmentStatus.Completed;

    private static IReadOnlyList<EnrollmentStatus> BuildTransitionChain(EnrollmentStatus target) => target switch
    {
        EnrollmentStatus.Screening => [EnrollmentStatus.Screening],
        EnrollmentStatus.ScreenFailed => [EnrollmentStatus.Screening, EnrollmentStatus.ScreenFailed],
        EnrollmentStatus.Enrolled => [EnrollmentStatus.Screening, EnrollmentStatus.Enrolled],
        EnrollmentStatus.Randomized => [EnrollmentStatus.Screening, EnrollmentStatus.Enrolled, EnrollmentStatus.Randomized],
        EnrollmentStatus.Active => [EnrollmentStatus.Screening, EnrollmentStatus.Enrolled, EnrollmentStatus.Active],
        EnrollmentStatus.Completed => [EnrollmentStatus.Screening, EnrollmentStatus.Enrolled, EnrollmentStatus.Active, EnrollmentStatus.Completed],
        _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unsupported legacy enrollment status."),
    };
}
