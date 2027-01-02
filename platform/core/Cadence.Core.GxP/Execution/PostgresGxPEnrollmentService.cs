using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Execution;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Cadence.Core.GxP.Execution;

/// <summary>
/// PostgreSQL-backed <see cref="IGxPEnrollmentService"/> persisting canonical participant enrollment lifecycle
/// records and gap-free study enrollment numbers in <c>core.enrollments</c> and
/// <c>core.study_enrollment_sequences</c> with forced PostgreSQL Tenant RLS and single-transaction
/// Merkle audit chaining (CORE-NFR-703).
/// </summary>
public sealed class PostgresGxPEnrollmentService(
    IServiceScopeFactory scopeFactory,
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IGxPEnrollmentService
{
    private const string AuditEntityName = "GxPEnrollment";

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
        string actorId = caller.ActorId.Trim();
        string reasonForChange = request.ReasonForChange.Trim();

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        using IDisposable? tenantBinding = scope.ServiceProvider.GetService<ITenantScope>()?.Bind(request.TenantId.Value);
        IGxPClinicalWriteLock? lockGuard = scope.ServiceProvider.GetService<IGxPClinicalWriteLock>();
        if (lockGuard is not null
            && !await lockGuard.IsWritableAsync(request.StudyId.ToString(), request.SiteId.ToString(), subjectCode, enrollmentId: null, cancellationToken).ConfigureAwait(false))
        {
            throw new GxPClinicalScopeLockedException(
                $"Write refused ({GxPClinicalScopeLockedException.LockActiveCode}): clinical scope for study '{request.StudyId}' site '{request.SiteId}' subject '{subjectCode}' is locked.");
        }

        ISiteActivationGate? siteActivationGate = scope.ServiceProvider.GetService<ISiteActivationGate>();
        if (siteActivationGate is not null)
        {
            SiteActivationStatus activation = await siteActivationGate
                .IsSiteActivatedAsync(TenantId.FromGuid(request.TenantId.Value), request.StudyId.ToString(), request.SiteId.ToString(), cancellationToken)
                .ConfigureAwait(false);
            if (!activation.IsActivated)
            {
                throw new GxPSiteNotActiveException(activation.Reason ?? $"Study site '{request.SiteId}' in study '{request.StudyId}' is not active.");
            }
        }

        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        try
        {
            return await db.ExecuteInTransactionAsync(
                async ct =>
                {
                    if (db.Database.IsNpgsql())
                    {
                        await AcquireAuditAdvisoryLockAsync(db, request.TenantId, ct).ConfigureAwait(false);
                    }

                    bool subjectExists = await db.Enrollments.AsNoTracking()
                        .AnyAsync(
                            e => e.TenantId == request.TenantId
                                && e.StudyId == request.StudyId
                                && e.SubjectCodeNormalized == normalizedSubject,
                            ct)
                        .ConfigureAwait(false);
                    if (subjectExists)
                    {
                        throw new InvalidOperationException($"Subject code '{subjectCode}' is already registered in study '{request.StudyId}'.");
                    }

                    bool idExists = await db.Enrollments.AsNoTracking()
                        .AnyAsync(e => e.TenantId == request.TenantId && e.EnrollmentId == enrollmentId, ct)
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

                    string auditBlockHash = await AppendEnrollmentAuditInTxAsync(
                        db,
                        request.TenantId,
                        actorId,
                        "SCREEN_ENROLLMENT",
                        enrollmentId.ToString("D"),
                        reasonForChange,
                        payloadJson,
                        nowUtc,
                        ct).ConfigureAwait(false);

                    string statusName = nameof(GxPEnrollmentStatus.Screening);
                    DateTime createdAt = nowUtc.UtcDateTime;
                    await db.Database.ExecuteSqlAsync(
                        $"""
                        INSERT INTO core.enrollments
                            (enrollment_id, tenant_id, study_id, site_id, participant_id, subject_code, subject_code_normalized,
                             status, enrollment_number, status_since_utc, audit_block_hash, version_index, created_at, created_by, reason_for_change, created_at_utc, updated_at_utc)
                        VALUES
                            ({enrollmentId}, {request.TenantId.Value}, {request.StudyId.Value}, {request.SiteId.Value}, {request.ParticipantId.Value},
                             {subjectCode}, {normalizedSubject}, {statusName}, {(int?)null}, {screenedAt}, {auditBlockHash}, {1L}, {createdAt}, {actorId}, {reasonForChange}, {nowUtc}, {nowUtc})
                        """,
                        ct).ConfigureAwait(false);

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
                        auditBlockHash,
                        1);
                },
                IsolationLevel.ReadCommitted,
                cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new InvalidOperationException($"Subject code '{subjectCode}' or enrollment '{enrollmentId:D}' already exists in study '{request.StudyId}'.", ex);
        }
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

        string actorId = caller.ActorId.Trim();
        string reasonForChange = request.ReasonForChange.Trim();

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        using IDisposable? tenantBinding = scope.ServiceProvider.GetService<ITenantScope>()?.Bind(request.TenantId.Value);
        IGxPClinicalWriteLock? lockGuard = scope.ServiceProvider.GetService<IGxPClinicalWriteLock>();
        ISiteActivationGate? siteActivationGate = scope.ServiceProvider.GetService<ISiteActivationGate>();
        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        return await db.ExecuteInTransactionAsync(
            async ct =>
            {
                CoreEnrollmentRecord? entity = db.Database.IsNpgsql()
                    ? await db.Enrollments
                        .FromSql($"SELECT * FROM core.enrollments WHERE tenant_id = {request.TenantId.Value} AND enrollment_id = {request.EnrollmentId} FOR UPDATE")
                        .AsNoTracking()
                        .FirstOrDefaultAsync(ct)
                        .ConfigureAwait(false)
                    : await db.Enrollments.AsNoTracking()
                        .FirstOrDefaultAsync(
                            e => e.TenantId == request.TenantId && e.EnrollmentId == request.EnrollmentId,
                            ct)
                        .ConfigureAwait(false);
                if (entity is null)
                {
                    throw new KeyNotFoundException($"Enrollment '{request.EnrollmentId:D}' was not found for tenant '{request.TenantId}'.");
                }

                if (lockGuard is not null
                    && !await lockGuard.IsWritableAsync(entity.StudyId.ToString(), entity.SiteId.ToString(), entity.SubjectCode, entity.EnrollmentId, ct).ConfigureAwait(false))
                {
                    throw new GxPClinicalScopeLockedException(
                        $"Write refused ({GxPClinicalScopeLockedException.LockActiveCode}): clinical scope for study '{entity.StudyId}' enrollment '{entity.EnrollmentId:D}' is locked.");
                }

                GxPEnrollmentStatus currentStatus = Enum.Parse<GxPEnrollmentStatus>(entity.Status, ignoreCase: true);
                if (!GxPEnrollmentTransitions.IsAllowed(currentStatus, request.TargetStatus))
                {
                    throw new InvalidOperationException($"Enrollment '{entity.EnrollmentId:D}' cannot transition from '{currentStatus}' to '{request.TargetStatus}'.");
                }

                if (request.TargetStatus == GxPEnrollmentStatus.Enrolled && siteActivationGate is not null)
                {
                    SiteActivationStatus activation = await siteActivationGate
                        .IsSiteActivatedAsync(TenantId.FromGuid(entity.TenantId.Value), entity.StudyId.ToString(), entity.SiteId.ToString(), ct)
                        .ConfigureAwait(false);
                    if (!activation.IsActivated)
                    {
                        throw new GxPSiteNotActiveException(activation.Reason ?? $"Study site '{entity.SiteId}' in study '{entity.StudyId}' is not active.");
                    }
                }

                DateTimeOffset nowUtc = _clock.UtcNow;
                DateTimeOffset effectiveAt = request.EffectiveAtUtc ?? nowUtc;
                int? enrollmentNumber = entity.EnrollmentNumber;
                if (request.TargetStatus == GxPEnrollmentStatus.Enrolled && enrollmentNumber is null)
                {
                    enrollmentNumber = await NextEnrollmentNumberAsync(db, request.TenantId.Value, entity.StudyId.Value, nowUtc.UtcDateTime, actorId, reasonForChange, ct)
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

                string auditBlockHash = await AppendEnrollmentAuditInTxAsync(
                    db,
                    request.TenantId,
                    actorId,
                    "CHANGE_ENROLLMENT_STATUS",
                    entity.EnrollmentId.ToString("D"),
                    reasonForChange,
                    payloadJson,
                    nowUtc,
                    ct).ConfigureAwait(false);

                int rowsAffected = await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE core.enrollments
                    SET status = {targetStatusName},
                        enrollment_number = {enrollmentNumber},
                        status_since_utc = {effectiveAt},
                        audit_block_hash = {auditBlockHash},
                        version_index = {nextVersion},
                        reason_for_change = {reasonForChange},
                        updated_at_utc = {nowUtc}
                    WHERE tenant_id = {request.TenantId.Value}
                      AND enrollment_id = {entity.EnrollmentId}
                      AND version_index = {expectedVersion}
                    """,
                    ct).ConfigureAwait(false);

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
                    auditBlockHash,
                    nextVersion);
            },
            IsolationLevel.ReadCommitted,
            cancellationToken).ConfigureAwait(false);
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

    private static Task AcquireAuditAdvisoryLockAsync(
        CoreAuthorityDbContext db,
        ClinicalTenantId tenantId,
        CancellationToken cancellationToken)
    {
        string lockKey = $"{CoreAuditDbContext.CoreSchemaName}|{tenantId.Value:D}|{AuditEntityName}";
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", cancellationToken);
    }

    private async Task<string> AppendEnrollmentAuditInTxAsync(
        CoreAuthorityDbContext db,
        ClinicalTenantId tenantId,
        string actorId,
        string action,
        string entityKey,
        string reasonForChange,
        string payloadJson,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        var input = new GxPAuditEntryInput(
            tenantId,
            actorId,
            action,
            AuditEntityName,
            entityKey,
            reasonForChange,
            payloadJson,
            occurredAtUtc);
        if (!db.Database.IsNpgsql())
        {
            GxPAuditChainEntry fallback = await _auditService.AppendAsync(input, cancellationToken).ConfigureAwait(false);
            return fallback.BlockHash;
        }

        AuditLogEntry entry = await CoreAuditTransactionWriter
            .AppendAsync(db.Database.GetDbConnection(), db.Database.CurrentTransaction!.GetDbTransaction(), input, cancellationToken)
            .ConfigureAwait(false);
        return entry.BlockHash;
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
