using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Execution;

/// <summary>
/// Tenant-RLS read-only implementation of <see cref="IKernelEnrollmentReader"/> over <c>kernel.enrollments</c>
/// joined with <c>kernel.study_sites</c> strictly within the <c>kernel</c> schema (K-TRUTH-1, K-XS-2, ADR-2250).
/// </summary>
internal sealed class KernelEnrollmentReader(KernelTenantDbContextFactory contexts) : IKernelEnrollmentReader
{
    public async Task<KernelEnrollmentReadModel?> GetAsync(
        TenantId tenant,
        EnrollmentId enrollmentId,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        var row = await (
                from enrollment in db.Enrollments.AsNoTracking()
                join studySite in db.StudySites.AsNoTracking()
                    on new { enrollment.TenantId, Id = enrollment.StudySiteId }
                    equals new { studySite.TenantId, studySite.Id }
                where enrollment.TenantId == tenant && enrollment.Id == enrollmentId
                select new { Enrollment = enrollment, studySite.SiteId })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return row is null ? null : ToReadModel(row.Enrollment, row.SiteId);
    }

    public async Task<IReadOnlyList<KernelEnrollmentReadModel>> ListByStudyAsync(
        TenantId tenant,
        StudyId studyId,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        var rows = await (
                from enrollment in db.Enrollments.AsNoTracking()
                join studySite in db.StudySites.AsNoTracking()
                    on new { enrollment.TenantId, Id = enrollment.StudySiteId }
                    equals new { studySite.TenantId, studySite.Id }
                where enrollment.TenantId == tenant && enrollment.StudyId == studyId
                select new { Enrollment = enrollment, studySite.SiteId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Select(static r => ToReadModel(r.Enrollment, r.SiteId))
            .OrderBy(static e => e.EnrollmentNumber ?? int.MaxValue)
            .ThenBy(static e => e.SubjectCode.Value, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<int> CountScreeningEnrollmentsAsync(
        TenantId tenant,
        StudyId studyId,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        return await db.Enrollments.AsNoTracking()
            .CountAsync(
                e => e.TenantId == tenant && e.StudyId == studyId && e.Status == EnrollmentStatus.Screening,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static KernelEnrollmentReadModel ToReadModel(Enrollment enrollment, SiteId siteId) =>
        new(
            enrollment.Id,
            enrollment.TenantId,
            enrollment.StudyId,
            siteId,
            enrollment.StudySiteId,
            enrollment.ParticipantId,
            enrollment.SubjectCode,
            enrollment.Status,
            enrollment.EnrollmentNumber,
            enrollment.StatusSince,
            enrollment.ContentHash,
            enrollment.VersionIndex);
}
