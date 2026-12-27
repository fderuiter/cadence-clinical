using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Scoped PostgreSQL-backed service for ICH E6(R3) Critical-to-Quality (CtQ) factor registration
/// and CtQ-linked CAPA lifecycle governance in schema <c>assure</c>.
/// </summary>
public interface IAssureCtqCapaService
{
    Task<CtqFactorSummary> RegisterCtqFactorAsync(
        GxPCallerContext caller,
        CtqFactorRegistration request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CtqFactorSummary>> ListCtqFactorsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);

    Task<AssureCapaSummary> OpenCapaAsync(
        GxPCallerContext caller,
        AssureCapaRequest request,
        CancellationToken cancellationToken = default);

    Task<AssureCapaSummary> CloseCapaAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid capaId,
        string resolutionReason,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AssureCapaSummary>> ListCapasAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}

internal sealed class AssureCtqCapaService(
    AssureDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<AssureDbContext> auditService,
    IGxPClinicalWriteLock writeLock) : IAssureCtqCapaService
{
    private readonly AssureDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AssureDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));

    public async Task<CtqFactorSummary> RegisterCtqFactorAsync(
        GxPCallerContext caller,
        CtqFactorRegistration request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AssureValidation.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FactorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RiskLevel);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ToleranceLimit);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        await EnsureStudyWritableAsync(request.StudyKey, cancellationToken).ConfigureAwait(false);

        Guid factorId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string code = request.FactorCode.Trim();
        string title = request.Title.Trim();
        string risk = request.RiskLevel.Trim();
        string tolerance = request.ToleranceLimit.Trim();
        string reason = request.ReasonForChange.Trim();

        string payloadJson = JsonSerializer.Serialize(new
        {
            factor_id = factorId,
            study_key = request.StudyKey.Value,
            factor_code = code,
            title,
            risk_level = risk,
            tolerance_limit = tolerance,
        });

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            bool exists = await _db.CtqFactors.AsNoTracking()
                .AnyAsync(
                    row => row.TenantId == request.TenantKey
                        && row.StudyKey == request.StudyKey
                        && row.FactorCode == code,
                    ct)
                .ConfigureAwait(false);
            if (exists)
            {
                throw new InvalidOperationException(
                    $"CtQ factor code '{code}' already exists for study '{request.StudyKey}'.");
            }

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "CREATE",
                    nameof(AssureCtqFactor),
                    factorId.ToString("D"),
                    reason,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AssureCtqFactor
            {
                Id = factorId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                FactorCode = code,
                Title = title,
                RiskLevel = risk,
                ToleranceLimit = tolerance,
                AuditBlockHash = auditEntry.BlockHash,
                RegisteredAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = reason,
                VersionIndex = 1,
            };

            _db.CtqFactors.Add(entity);
            return ToSummary(entity);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CtqFactorSummary>> ListCtqFactorsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        List<AssureCtqFactor> rows = await _db.CtqFactors.AsNoTracking()
            .Where(row => row.TenantId == tenantKey && row.StudyKey == studyKey)
            .OrderBy(row => row.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(ToSummary).ToArray();
    }

    public async Task<AssureCapaSummary> OpenCapaAsync(
        GxPCallerContext caller,
        AssureCapaRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AssureValidation.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);
        if (request.CtqFactorId == Guid.Empty)
        {
            throw new ArgumentException("CtqFactorId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.CapaCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Severity);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        await EnsureStudyWritableAsync(request.StudyKey, cancellationToken).ConfigureAwait(false);

        Guid capaId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string capaCode = request.CapaCode.Trim();
        string severity = request.Severity.Trim();
        string description = request.Summary.Trim();
        string reason = request.ReasonForChange.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            bool ctqExists = await _db.CtqFactors.AsNoTracking()
                .AnyAsync(
                    row => row.Id == request.CtqFactorId
                        && row.TenantId == request.TenantKey
                        && row.StudyKey == request.StudyKey,
                    ct)
                .ConfigureAwait(false);
            if (!ctqExists)
            {
                throw new InvalidOperationException(
                    $"CtQ factor '{request.CtqFactorId:D}' was not found for study '{request.StudyKey}'.");
            }

            string payloadJson = JsonSerializer.Serialize(new
            {
                capa_id = capaId,
                study_key = request.StudyKey.Value,
                ctq_factor_id = request.CtqFactorId,
                capa_code = capaCode,
                severity,
                status = "Open",
                summary = description,
            });

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "OPEN_CAPA",
                    nameof(AssureCapaRecord),
                    capaId.ToString("D"),
                    reason,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AssureCapaRecord
            {
                Id = capaId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                CtqFactorId = request.CtqFactorId,
                CapaCode = capaCode,
                Severity = severity,
                Status = "Open",
                Summary = description,
                AuditBlockHash = auditEntry.BlockHash,
                OpenedAtUtc = nowUtc,
                ClosedAtUtc = null,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = reason,
                VersionIndex = 1,
            };

            _db.CapaRecords.Add(entity);
            return ToSummary(entity);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AssureCapaSummary> CloseCapaAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid capaId,
        string resolutionReason,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AssureValidation.ValidateCallerAndScope(caller, tenantKey, studyKey);
        if (capaId == Guid.Empty)
        {
            throw new ArgumentException("CapaId must be non-empty.", nameof(capaId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(resolutionReason);
        await EnsureStudyWritableAsync(studyKey, cancellationToken).ConfigureAwait(false);

        DateTimeOffset nowUtc = _clock.UtcNow;
        string trimmedReason = resolutionReason.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AssureCapaRecord? existing = await _db.CapaRecords
                .SingleOrDefaultAsync(
                    row => row.Id == capaId && row.TenantId == tenantKey && row.StudyKey == studyKey,
                    ct)
                .ConfigureAwait(false);

            if (existing is null)
            {
                throw new KeyNotFoundException($"CAPA '{capaId:D}' was not found for study '{studyKey}'.");
            }

            if (string.Equals(existing.Status, "Closed", StringComparison.OrdinalIgnoreCase))
            {
                return ToSummary(existing);
            }

            string payloadJson = JsonSerializer.Serialize(new
            {
                capa_id = existing.Id,
                study_key = studyKey.Value,
                ctq_factor_id = existing.CtqFactorId,
                capa_code = existing.CapaCode,
                status = "Closed",
                closed_at_utc = nowUtc,
            });

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    tenantKey,
                    caller.ActorId,
                    "CLOSE_CAPA",
                    nameof(AssureCapaRecord),
                    existing.Id.ToString("D"),
                    trimmedReason,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            existing.Status = "Closed";
            existing.ClosedAtUtc = nowUtc;
            existing.AuditBlockHash = auditEntry.BlockHash;
            existing.ReasonForChange = trimmedReason;
            existing.VersionIndex += 1;

            return ToSummary(existing);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AssureCapaSummary>> ListCapasAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        List<AssureCapaRecord> rows = await _db.CapaRecords.AsNoTracking()
            .Where(row => row.TenantId == tenantKey && row.StudyKey == studyKey)
            .OrderBy(row => row.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(ToSummary).ToArray();
    }

    private async Task EnsureStudyWritableAsync(ClinicalStudyId studyKey, CancellationToken cancellationToken)
    {
        bool writable = await _writeLock
            .IsWritableAsync(studyKey.Value.ToString("D"), siteCode: null, subjectCode: null, cancellationToken)
            .ConfigureAwait(false);
        if (!writable)
        {
            throw new StudyLockActiveException(
                studyKey,
                $"Write refused ({StudyLockActiveException.LockActiveCode}): study '{studyKey}' is locked.");
        }
    }

    private static CtqFactorSummary ToSummary(AssureCtqFactor entity) =>
        new(
            entity.Id,
            entity.TenantId,
            entity.StudyKey,
            entity.FactorCode,
            entity.Title,
            entity.RiskLevel,
            entity.ToleranceLimit,
            entity.AuditBlockHash,
            entity.RegisteredAtUtc);

    private static AssureCapaSummary ToSummary(AssureCapaRecord entity) =>
        new(
            entity.Id,
            entity.TenantId,
            entity.StudyKey,
            entity.CtqFactorId,
            entity.CapaCode,
            entity.Severity,
            entity.Status,
            entity.Summary,
            entity.AuditBlockHash,
            entity.OpenedAtUtc,
            entity.ClosedAtUtc);
}
