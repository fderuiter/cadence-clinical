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
using Cadence.Kernel;
using Cadence.Kernel.Execution;
using Cadence.Kernel.References;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Cadence.Products.Folio.ESource;

/// <summary>Thrown when an eSource attestation targets a locked clinical scope (423 Locked).</summary>
public sealed class FolioClinicalScopeLockedException(string message) : InvalidOperationException(message);

/// <summary>Thrown when an eSource attestation references a form that does not exist in the target tenant/study (404 Not Found).</summary>
public sealed class FolioFormNotFoundException(string message) : KeyNotFoundException(message);

/// <summary>Thrown when caller-supplied scope fields contradict the canonical eCRF form's authoritative scope (409 Conflict).</summary>
public sealed class FolioScopeMismatchException(string message) : InvalidOperationException(message);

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
    IGxPClinicalWriteLock? writeLock = null,
    IClinicalFormScopeResolver? formScopeResolver = null) : IFolioESourceService
{
    private readonly FolioDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<FolioDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPScopeGuard? _scopeGuard = scopeGuard;
    private readonly IGxPClinicalWriteLock? _writeLock = writeLock;
    private readonly IClinicalFormScopeResolver? _formScopeResolver = formScopeResolver;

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

        ClinicalFormScope? formScope = _formScopeResolver is null
            ? null
            : await _formScopeResolver.ResolveAsync(
                new TenantId(request.TenantKey.Value),
                request.FormId,
                cancellationToken).ConfigureAwait(false);
        if (formScope is null
            || formScope.TenantId != request.TenantKey.Value
            || formScope.StudyId != request.StudyKey.Value)
        {
            throw new FolioFormNotFoundException(
                $"Canonical eCRF form '{request.FormId:D}' was not found in study '{request.StudyKey}'.");
        }

        if (_writeLock is not null)
        {
            await _writeLock.EnsureWritableOrThrowAsync(
                request.StudyKey.ToString(),
                formScope.SiteCode,
                formScope.SubjectCode,
                formScope.EnrollmentId,
                cancellationToken).ConfigureAwait(false);
        }

        ValidateRequestedScopeMatchesCanonical(request, formScope);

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

    private static void ValidateRequestedScopeMatchesCanonical(
        FolioESourceAttestationRequest request,
        ClinicalFormScope formScope)
    {
        if (request.EnrollmentId is { } requestedEnrollmentId
            && requestedEnrollmentId != Guid.Empty
            && requestedEnrollmentId != formScope.EnrollmentId)
        {
            throw new FolioScopeMismatchException(
                $"Requested enrollment '{requestedEnrollmentId:D}' does not match canonical eCRF form '{formScope.FormId:D}' enrollment '{formScope.EnrollmentId:D}'.");
        }

        if (!string.IsNullOrWhiteSpace(request.SiteCode))
        {
            string requestedSite = request.SiteCode.Trim();
            if (!MatchesCanonicalSite(requestedSite, formScope))
            {
                throw new FolioScopeMismatchException(
                    $"Requested site '{requestedSite}' does not match canonical eCRF form '{formScope.FormId:D}' site '{formScope.SiteCode ?? "<none>"}'.");
            }
        }

        if (!string.IsNullOrWhiteSpace(request.SubjectCode))
        {
            string requestedSubject = request.SubjectCode.Trim();
            if (string.IsNullOrWhiteSpace(formScope.SubjectCode)
                || !string.Equals(requestedSubject, formScope.SubjectCode.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new FolioScopeMismatchException(
                    $"Requested subject '{requestedSubject}' does not match canonical eCRF form '{formScope.FormId:D}' subject '{formScope.SubjectCode ?? "<none>"}'.");
            }
        }
    }

    private static bool MatchesCanonicalSite(string requestedSite, ClinicalFormScope formScope)
    {
        if (!string.IsNullOrWhiteSpace(formScope.SiteCode)
            && string.Equals(requestedSite, formScope.SiteCode.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (Guid.TryParse(requestedSite, out Guid requestedGuid) && requestedGuid != Guid.Empty)
        {
            return (formScope.StudySiteId is { } studySiteId && requestedGuid == studySiteId)
                || (formScope.SiteId is { } siteId && requestedGuid == siteId);
        }

        if (NodeRef.TryParse(requestedSite, out NodeRef? siteNode)
            && siteNode is { Kind: NodeKinds.StudySite }
            && formScope.StudySiteId is { } refStudySiteId
            && siteNode.Id == refStudySiteId)
        {
            return true;
        }

        return false;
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
