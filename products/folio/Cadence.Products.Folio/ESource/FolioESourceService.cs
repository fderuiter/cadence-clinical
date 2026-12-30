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
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Cadence.Products.Folio.ESource;

/// <summary>Thrown when an eSource attestation targets a locked clinical scope (423 Locked).</summary>
public sealed class FolioClinicalScopeLockedException(string message) : InvalidOperationException(message);

/// <summary>Thrown when an eSource attestation duplicates an existing external record (409 Conflict).</summary>
public sealed class FolioESourceDuplicateException(string message) : InvalidOperationException(message);

/// <summary>
/// Scoped PostgreSQL-backed service attesting electronic source (eSource) captures with SHA-256 digests,
/// 21 CFR Part 11 e-signatures, forced tenant RLS, clinical write-lock checks, and duplicate record guards.
/// </summary>
public sealed class FolioESourceService(
    FolioDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<FolioDbContext> auditService,
    IGxPESignatureService signatureService,
    IGxPScopeGuard? scopeGuard = null,
    IGxPClinicalWriteLock? writeLock = null) : IFolioESourceService
{
    private readonly FolioDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<FolioDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPScopeGuard? _scopeGuard = scopeGuard;
    private readonly IGxPClinicalWriteLock? _writeLock = writeLock;

    /// <inheritdoc />
    public async Task<FolioESourceSummary> AttestSourceAsync(
        GxPCallerContext caller,
        FolioESourceAttestationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        FolioGuard.ValidateCallerAndTenant(caller, request.TenantKey, request.ReasonForChange);

        if (request.StudyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(request));
        }

        if (request.FormId == Guid.Empty)
        {
            throw new ArgumentException("FormId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.SourceSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ExternalRecordId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PayloadCanonicalJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);

        if (_scopeGuard is not null && !_scopeGuard.CanAccessStudy(caller, request.StudyKey.ToString()))
        {
            throw new UnauthorizedAccessException($"Caller '{caller.ActorId}' is not authorized for study '{request.StudyKey}'.");
        }

        if (_writeLock is not null)
        {
            string? resolvedSiteId = string.IsNullOrWhiteSpace(request.SiteCode) ? null : request.SiteCode.Trim();
            string? resolvedSubjectCode = string.IsNullOrWhiteSpace(request.SubjectCode) ? null : request.SubjectCode.Trim();
            Guid? resolvedEnrollmentId = request.EnrollmentId is { } eid && eid != Guid.Empty ? eid : null;

            if (resolvedSiteId is null || resolvedSubjectCode is null)
            {
                FolioFormRecord? form = await _db.FormRecords
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        f => f.TenantId == request.TenantKey
                            && f.StudyKey == request.StudyKey
                            && f.Id == request.FormId,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (form is not null)
                {
                    resolvedSiteId ??= form.SiteKey.IsEmpty ? null : form.SiteKey.ToString();
                    resolvedSubjectCode ??= form.ParticipantKey.IsEmpty ? null : form.ParticipantKey.ToString();
                }
            }

            if (!await _writeLock.IsWritableAsync(
                    request.StudyKey.ToString(),
                    resolvedSiteId,
                    resolvedSubjectCode,
                    resolvedEnrollmentId,
                    cancellationToken).ConfigureAwait(false))
            {
                throw new FolioClinicalScopeLockedException(
                    $"Clinical scope for study '{request.StudyKey}' is locked; eSource attestation is rejected.");
            }
        }

        Guid attestationId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string actorId = caller.ActorId.Trim();
        string sourceSystem = request.SourceSystem.Trim();
        string externalRecordId = request.ExternalRecordId.Trim();
        string signerDisplayName = request.SignerDisplayName.Trim();
        string reasonForChange = request.ReasonForChange.Trim();
        string payloadSha256 = FolioGuard.ComputeSha256(request.PayloadCanonicalJson);

        try
        {
            return await _db.ExecuteGxPProductWriteAsync(async ct =>
            {
                bool duplicateExists = await _db.ESourceAttestations
                    .AsNoTracking()
                    .AnyAsync(
                        e => e.TenantId == request.TenantKey
                            && e.StudyKey == request.StudyKey
                            && e.SourceSystem == sourceSystem
                            && e.ExternalRecordId == externalRecordId,
                        ct)
                    .ConfigureAwait(false);
                if (duplicateExists)
                {
                    throw new FolioESourceDuplicateException(
                        $"eSource record '{externalRecordId}' from source system '{sourceSystem}' is already attested for study '{request.StudyKey}'.");
                }

                GxPSignatureReceipt receipt = _signatureService.Sign(new GxPSignatureRequest(
                    request.TenantKey,
                    actorId,
                    signerDisplayName,
                    "ATTEST_ESOURCE_ORIGIN",
                    "FolioESourceAttestation",
                    attestationId.ToString("D"),
                    1,
                    payloadSha256,
                    reasonForChange));

                string payloadJson = JsonSerializer.Serialize(new
                {
                    attestation_id = attestationId,
                    form_id = request.FormId,
                    source_system = sourceSystem,
                    external_record_id = externalRecordId,
                    payload_sha256 = payloadSha256,
                    signature_receipt_id = receipt.SignatureId,
                });

                GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                    _db,
                    new GxPAuditEntryInput(
                        request.TenantKey,
                        actorId,
                        "ATTEST_ESOURCE",
                        "FolioESourceAttestation",
                        attestationId.ToString("D"),
                        reasonForChange,
                        payloadJson,
                        nowUtc),
                    ct).ConfigureAwait(false);

                var entity = new FolioESourceAttestation
                {
                    Id = attestationId,
                    TenantId = request.TenantKey,
                    StudyKey = request.StudyKey,
                    FormId = request.FormId,
                    SourceSystem = sourceSystem,
                    ExternalRecordId = externalRecordId,
                    PayloadSha256 = payloadSha256,
                    SignatureReceiptId = receipt.SignatureId.ToString("D"),
                    AuditBlockHash = auditEntry.BlockHash,
                    AttestedAtUtc = nowUtc,
                    CreatedAt = nowUtc.UtcDateTime,
                    CreatedBy = actorId,
                    ReasonForChange = reasonForChange,
                    VersionIndex = 1,
                };

                _db.ESourceAttestations.Add(entity);
                return ToSummary(entity);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new FolioESourceDuplicateException(
                $"eSource record '{externalRecordId}' from source system '{sourceSystem}' is already attested for study '{request.StudyKey}'.");
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FolioESourceSummary>> ListAttestationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        List<FolioESourceAttestation> rows = await _db.ESourceAttestations
            .AsNoTracking()
            .Where(e => e.TenantId == tenantKey && e.StudyKey == studyKey)
            .OrderBy(e => e.AttestedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. rows.Select(ToSummary)];
    }

    private static FolioESourceSummary ToSummary(FolioESourceAttestation entity) =>
        new(
            entity.Id,
            entity.TenantId,
            entity.StudyKey,
            entity.FormId,
            entity.SourceSystem,
            entity.ExternalRecordId,
            entity.PayloadSha256,
            entity.SignatureReceiptId,
            entity.AuditBlockHash,
            entity.AttestedAtUtc);
}
