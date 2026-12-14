using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Execution;

/// <summary>
/// PostgreSQL-backed <see cref="IGxPEnrollmentService"/> persisting canonical participant enrollment lifecycle
/// records and gap-free study enrollment numbers in <c>core.enrollments</c> and
/// <c>core.study_enrollment_sequences</c> with forced PostgreSQL Tenant RLS and Merkle audit chaining (CORE-NFR-703).
/// </summary>
public sealed class PostgresGxPEnrollmentService(
    IServiceScopeFactory scopeFactory,
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IGxPEnrollmentService
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));

    /// <inheritdoc />
    public async Task<GxPEnrollmentRecord> ScreenAsync(
        GxPCallerContext caller,
        GxPScreenEnrollmentRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ValidateActorAndScope(caller, request.TenantId, request.ReasonForChange);
        if (request.StudyId.IsEmpty) throw new ArgumentException("StudyId must be non-empty.", nameof(request));
        if (request.SiteId.IsEmpty) throw new ArgumentException("SiteId must be non-empty.", nameof(request));
        if (request.ParticipantId.IsEmpty) throw new ArgumentException("ParticipantId must be non-empty.", nameof(request));
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SubjectCode);

        string subjectCode = request.SubjectCode.Trim();
        string normalizedSubject = subjectCode.ToUpperInvariant();
        Guid enrollmentId = request.EnrollmentId is { } given && given != Guid.Empty ? given : Guid.CreateVersion7();

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        using IDisposable? tenantBinding = scope.ServiceProvider.GetService<ITenantScope>()?.Bind(request.TenantId.Value);
        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        bool subjectExists = await db.Enrollments.AsNoTracking()
            .AnyAsync(
                e => e.TenantId == request.TenantId
                    && e.StudyId == request.StudyId
                    && e.SubjectCodeNormalized == normalizedSubject,
                cancellationToken)
            .ConfigureAwait(false);
        if (subjectExists)
        {
            throw new InvalidOperationException($"Subject code '{subjectCode}' is already registered in study '{request.StudyId}'.");
        }

        bool idExists = await db.Enrollments.AsNoTracking()
            .AnyAsync(e => e.TenantId == request.TenantId && e.EnrollmentId == enrollmentId, cancellationToken)
            .ConfigureAwait(false);
        if (idExists)
        {
            throw new InvalidOperationException($"Enrollment '{enrollmentId:D}' already exists.");
        }

        DateTimeOffset nowUtc = _clock.UtcNow;
        DateTimeOffset screenedAt = request.ScreenedAtUtc ?? nowUtc;
        string payloadJson = JsonSerializer.Serialize(new
        {
            enrollment_id = enrollmentId,
            study_id = request.StudyId.Value,
            site_id = request.SiteId.Value,
            participant_id = request.ParticipantId.Value,
            subject_code = subjectCode,
            status = nameof(GxPEnrollmentStatus.Screening),
            status_since_utc = screenedAt,
        });

        GxPAuditChainEntry auditEntry = await _auditService.AppendAsync(
            new GxPAuditEntryInput(
                request.TenantId,
                caller.ActorId.Trim(),
                "SCREEN_ENROLLMENT",
                "GxPEnrollment",
                enrollmentId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc),
            cancellationToken).ConfigureAwait(false);

        string statusName = nameof(GxPEnrollmentStatus.Screening);
        DateTime createdAt = nowUtc.UtcDateTime;
        string createdBy = caller.ActorId.Trim();
        string reasonForChange = request.ReasonForChange.Trim();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO core.enrollments
                (enrollment_id, tenant_id, study_id, site_id, participant_id, subject_code, subject_code_normalized,
                 status, enrollment_number, status_since_utc, audit_block_hash, version_index, created_at, created_by, reason_for_change, created_at_utc, updated_at_utc)
            VALUES
                ({enrollmentId}, {request.TenantId.Value}, {request.StudyId.Value}, {request.SiteId.Value}, {request.ParticipantId.Value},
                 {subjectCode}, {normalizedSubject}, {statusName}, {(int?)null}, {screenedAt}, {auditEntry.BlockHash}, {1L}, {createdAt}, {createdBy}, {reasonForChange}, {nowUtc}, {nowUtc})
            """,
            cancellationToken).ConfigureAwait(false);

        return new GxPEnrollmentRecord(
            enrollmentId,
            request.TenantId,
            request.StudyId,
            request.SiteId,
            request.ParticipantId,
            subjectCode,
            GxPEnrollmentStatus.Screening,
            null,
            screenedAt,
            auditEntry.BlockHash,
            1);
    }

    /// <inheritdoc />
    public async Task<GxPEnrollmentRecord> ChangeStatusAsync(
        GxPCallerContext caller,
        GxPChangeEnrollmentStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ValidateActorAndScope(caller, request.TenantId, request.ReasonForChange);
        if (request.EnrollmentId == Guid.Empty) throw new ArgumentException("EnrollmentId must be non-empty.", nameof(request));

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        using IDisposable? tenantBinding = scope.ServiceProvider.GetService<ITenantScope>()?.Bind(request.TenantId.Value);
        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        CoreEnrollmentRecord? entity = await db.Enrollments.AsNoTracking()
            .FirstOrDefaultAsync(
                e => e.TenantId == request.TenantId && e.EnrollmentId == request.EnrollmentId,
                cancellationToken)
            .ConfigureAwait(false);
        if (entity is null)
        {
            throw new KeyNotFoundException($"Enrollment '{request.EnrollmentId:D}' was not found for tenant '{request.TenantId}'.");
        }

        GxPEnrollmentStatus currentStatus = Enum.Parse<GxPEnrollmentStatus>(entity.Status, ignoreCase: true);
        if (!GxPEnrollmentTransitions.IsAllowed(currentStatus, request.TargetStatus))
        {
            throw new InvalidOperationException($"Enrollment '{entity.EnrollmentId:D}' cannot transition from '{currentStatus}' to '{request.TargetStatus}'.");
        }

        DateTimeOffset nowUtc = _clock.UtcNow;
        DateTimeOffset effectiveAt = request.EffectiveAtUtc ?? nowUtc;
        string actorId = caller.ActorId.Trim();
        string reasonForChange = request.ReasonForChange.Trim();
        int? enrollmentNumber = entity.EnrollmentNumber;
        if (request.TargetStatus == GxPEnrollmentStatus.Enrolled && enrollmentNumber is null)
        {
            enrollmentNumber = await NextEnrollmentNumberAsync(db, request.TenantId.Value, entity.StudyId.Value, nowUtc.UtcDateTime, actorId, reasonForChange, cancellationToken)
                .ConfigureAwait(false);
        }

        long expectedVersion = entity.VersionIndex;
        long nextVersion = expectedVersion + 1;
        string targetStatusName = request.TargetStatus.ToString();
        string payloadJson = JsonSerializer.Serialize(new
        {
            enrollment_id = entity.EnrollmentId,
            study_id = entity.StudyId.Value,
            subject_code = entity.SubjectCode,
            previous_status = currentStatus.ToString(),
            status = targetStatusName,
            enrollment_number = enrollmentNumber,
            status_since_utc = effectiveAt,
            version_index = nextVersion,
        });

        GxPAuditChainEntry auditEntry = await _auditService.AppendAsync(
            new GxPAuditEntryInput(
                request.TenantId,
                actorId,
                "CHANGE_ENROLLMENT_STATUS",
                "GxPEnrollment",
                entity.EnrollmentId.ToString("D"),
                reasonForChange,
                payloadJson,
                nowUtc),
            cancellationToken).ConfigureAwait(false);

        int rowsAffected = await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE core.enrollments
            SET status = {targetStatusName},
                enrollment_number = {enrollmentNumber},
                status_since_utc = {effectiveAt},
                audit_block_hash = {auditEntry.BlockHash},
                version_index = {nextVersion},
                reason_for_change = {reasonForChange},
                updated_at_utc = {nowUtc}
            WHERE tenant_id = {request.TenantId.Value}
              AND enrollment_id = {entity.EnrollmentId}
              AND version_index = {expectedVersion}
            """,
            cancellationToken).ConfigureAwait(false);

        if (rowsAffected == 0)
        {
            throw new DbUpdateConcurrencyException($"Enrollment '{entity.EnrollmentId:D}' was modified concurrently.");
        }

        return new GxPEnrollmentRecord(
            entity.EnrollmentId,
            entity.TenantId,
            entity.StudyId,
            entity.SiteId,
            entity.ParticipantId,
            entity.SubjectCode,
            request.TargetStatus,
            enrollmentNumber,
            effectiveAt,
            auditEntry.BlockHash,
            nextVersion);
    }

    /// <inheritdoc />
    public async Task<GxPEnrollmentRecord?> GetAsync(
        ClinicalTenantId tenantId,
        Guid enrollmentId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId.IsEmpty || enrollmentId == Guid.Empty)
        {
            return null;
        }

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        using IDisposable? tenantBinding = scope.ServiceProvider.GetService<ITenantScope>()?.Bind(tenantId.Value);
        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        CoreEnrollmentRecord? entity = await db.Enrollments.AsNoTracking()
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.EnrollmentId == enrollmentId, cancellationToken)
            .ConfigureAwait(false);
        return entity is null ? null : ToModel(entity);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GxPEnrollmentRecord>> ListByStudyAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId.IsEmpty || studyId.IsEmpty)
        {
            return [];
        }

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        using IDisposable? tenantBinding = scope.ServiceProvider.GetService<ITenantScope>()?.Bind(tenantId.Value);
        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        List<CoreEnrollmentRecord> rows = await db.Enrollments.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.StudyId == studyId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Select(ToModel)
            .OrderBy(static e => e.EnrollmentNumber ?? int.MaxValue)
            .ThenBy(static e => e.SubjectCode, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<int> CountScreeningEnrollmentsAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId.IsEmpty || studyId.IsEmpty)
        {
            return 0;
        }

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        using IDisposable? tenantBinding = scope.ServiceProvider.GetService<ITenantScope>()?.Bind(tenantId.Value);
        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        return await db.Enrollments.AsNoTracking()
            .CountAsync(
                e => e.TenantId == tenantId
                    && e.StudyId == studyId
                    && e.Status == nameof(GxPEnrollmentStatus.Screening),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<int> NextEnrollmentNumberAsync(
        CoreAuthorityDbContext db,
        Guid tenantId,
        Guid studyId,
        DateTime createdAt,
        string createdBy,
        string reasonForChange,
        CancellationToken cancellationToken)
    {
        List<int> assigned = await db.Database
            .SqlQuery<int>(
                $"""
                INSERT INTO core.study_enrollment_sequences
                    (tenant_id, study_id, last_number, created_at, created_by, reason_for_change, version_index)
                VALUES
                    ({tenantId}, {studyId}, 1, {createdAt}, {createdBy}, {reasonForChange}, {1L})
                ON CONFLICT (tenant_id, study_id)
                DO UPDATE SET
                    last_number = core.study_enrollment_sequences.last_number + 1,
                    reason_for_change = EXCLUDED.reason_for_change,
                    version_index = core.study_enrollment_sequences.version_index + 1
                RETURNING last_number AS "Value"
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return assigned.Single();
    }

    private static void ValidateActorAndScope(GxPCallerContext caller, ClinicalTenantId tenantId, string reasonForChange)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId) || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Caller must carry a non-empty authenticated ActorId and never 'system'.", nameof(caller));
        }

        if (tenantId.IsEmpty) throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        if (caller.TenantId != tenantId) throw new UnauthorizedAccessException("Caller tenant scope does not match the requested enrollment tenant.");
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);
    }

    private static GxPEnrollmentRecord ToModel(CoreEnrollmentRecord entity) =>
        new(
            entity.EnrollmentId,
            entity.TenantId,
            entity.StudyId,
            entity.SiteId,
            entity.ParticipantId,
            entity.SubjectCode,
            Enum.Parse<GxPEnrollmentStatus>(entity.Status, ignoreCase: true),
            entity.EnrollmentNumber,
            entity.StatusSinceUtc,
            entity.AuditBlockHash,
            entity.VersionIndex);
}
