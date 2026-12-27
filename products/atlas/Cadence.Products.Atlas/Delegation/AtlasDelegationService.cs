using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cadence.Products.Atlas.Delegation;

/// <summary>
/// Hardened Delegation of Authority (DoA) service persisted in <see cref="AtlasDbContext"/>,
/// routing all grants and revocations through <see cref="IGxPAuthorityMutationPort"/> (PostgreSQL <c>kernel.grants</c>),
/// enforcing <see cref="IGxPClinicalWriteLock"/>, delegator capability-subset checks, 21 CFR Part 11 e-signature
/// revision binding (<c>TargetRevision == VersionIndex == 1</c>), and blinding isolation against <c>allocate.*</c>.
/// </summary>
public sealed partial class AtlasDelegationService(
    AtlasDbContext db,
    IGxPAuthorityMutationPort authorityMutationPort,
    IGxPClinicalWriteLock writeLock,
    IGxPClock clock,
    IGxPMerkleAuditService<AtlasDbContext> auditService,
    IGxPESignatureService signatureService,
    IGxPAuthorityStore? legacyAuthorityStore = null,
    IGxPAuthorityEvaluator? authorityEvaluator = null,
    ILogger<AtlasDelegationService>? logger = null) : IAtlasDelegationService
{
    private readonly AtlasDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPAuthorityMutationPort _authorityMutationPort = authorityMutationPort ?? throw new ArgumentNullException(nameof(authorityMutationPort));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AtlasDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPAuthorityStore? _legacyAuthorityStore = legacyAuthorityStore;
    private readonly IGxPAuthorityEvaluator? _authorityEvaluator = authorityEvaluator;
    private readonly ILogger<AtlasDelegationService> _logger = logger ?? NullLogger<AtlasDelegationService>.Instance;

    /// <summary>
    /// Returns true when <paramref name="capability"/> targets blinding-sensitive <c>allocate.*</c> or treatment-arm scope.
    /// </summary>
    public static bool IsForbiddenAllocateCapability(string? capability)
    {
        if (string.IsNullOrWhiteSpace(capability))
        {
            return false;
        }

        string normalized = capability.Trim();
        return normalized.StartsWith("allocate.", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("allocate:", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("treatment_arm", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("randomization_arm", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<DoaPropagationReceipt> GrantDelegationAsync(
        GxPCallerContext caller,
        DoaAssignmentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        ValidateScopeIds(request.StudyKey, request.SiteKey);
        ValidateActorAndCapability(request.AssigneeActorId, request.Capability);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SigningIntent);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string assignee = request.AssigneeActorId.Trim();
        string capability = request.Capability.Trim();
        string? scopeKey = string.IsNullOrWhiteSpace(request.ScopeKey) ? null : request.ScopeKey.Trim();
        string reason = request.ReasonForChange.Trim();

        await EnsureScopeWritableAsync(request.StudyKey, request.SiteKey, cancellationToken).ConfigureAwait(false);

        GxPDelegatorAuthorityCheck delegatorCheck = await _authorityMutationPort
            .VerifyDelegatorAuthorityAsync(caller, capability, request.StudyKey, request.SiteKey, scopeKey, cancellationToken)
            .ConfigureAwait(false);
        if (!delegatorCheck.IsAuthorized)
        {
            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' does not hold delegable authority for capability '{capability}' at the target scope.");
        }

        int revocationGeneration = await _db.DoaAssignmentRecords
            .AsNoTracking()
            .CountAsync(
                r => r.TenantId == request.TenantKey
                    && r.StudyKey == request.StudyKey
                    && r.SiteKey == request.SiteKey
                    && r.AssigneeActorId == assignee
                    && r.Capability == capability
                    && r.ScopeKey == scopeKey
                    && r.Status == "Revoked",
                cancellationToken)
            .ConfigureAwait(false);

        string idempotencyKey = ComputeDeterministicGrantIdempotencyKey(
            request.TenantKey,
            request.StudyKey,
            request.SiteKey,
            assignee,
            capability,
            scopeKey,
            revocationGeneration);
        Guid plannedGrantId = DeriveDeterministicGuid(idempotencyKey);

        Guid recordId = Guid.CreateVersion7();
        DateTimeOffset recordedAtUtc = _clock.UtcNow;
        string digest = ComputeRecordDigest(recordId, request.TenantKey, request.StudyKey, request.SiteKey, assignee, capability, scopeKey, "Active");

        GxPAuthorityMutationResult mutation;
        try
        {
            mutation = await _authorityMutationPort
                .GrantAsync(
                    new GxPAuthorityGrantRequest(
                        request.TenantKey,
                        caller.ActorId,
                        assignee,
                        capability,
                        request.StudyKey,
                        request.SiteKey,
                        scopeKey,
                        reason,
                        IdempotencyKey: idempotencyKey,
                        WithGrantOption: false,
                        ParentGrantId: delegatorCheck.ParentGrantId,
                        PlannedGrantId: plannedGrantId),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not UnauthorizedAccessException and not ArgumentException and not KeyNotFoundException)
        {
            await TryCompensateFailedGrantAsync(
                request,
                caller.ActorId,
                assignee,
                capability,
                scopeKey,
                plannedGrantId,
                "post-dispatch transport or cancellation failure").ConfigureAwait(false);
            throw;
        }

        try
        {
            return await _db.ExecuteGxPProductWriteAsync(async ct =>
            {
                GxPSignatureReceipt signature = _signatureService.Sign(new GxPSignatureRequest(
                    request.TenantKey,
                    caller.ActorId,
                    request.SignerDisplayName.Trim(),
                    request.SigningIntent.Trim(),
                    "AtlasDoaAssignmentRecord",
                    recordId.ToString("D"),
                    1,
                    digest,
                    reason,
                    request.SignatureTokenId));

                string payloadJson = JsonSerializer.Serialize(new
                {
                    assignment_record_id = recordId,
                    kernel_grant_id = mutation.GrantId,
                    study_key = request.StudyKey.Value,
                    site_key = request.SiteKey.Value,
                    assignee_actor_id = assignee,
                    capability,
                    scope_key = scopeKey,
                    status = "Active",
                    effective_immediately = mutation.EffectiveImmediately,
                    propagation_latency_ms = mutation.PropagationLatencyMs,
                    signature_receipt_id = signature.SignatureId,
                    signature_token_id = signature.SignatureTokenId,
                });

                GxPAuditChainEntry audit = await _auditService.StageAppendAsync(
                    _db,
                    new GxPAuditEntryInput(
                        request.TenantKey,
                        caller.ActorId,
                        "GRANT_DOA",
                        "AtlasDoaAssignmentRecord",
                        recordId.ToString("D"),
                        reason,
                        payloadJson,
                        recordedAtUtc),
                    ct).ConfigureAwait(false);

                var record = new AtlasDoaAssignmentRecord
                {
                    Id = recordId,
                    TenantId = request.TenantKey,
                    StudyKey = request.StudyKey,
                    SiteKey = request.SiteKey,
                    AssigneeActorId = assignee,
                    Capability = capability,
                    ScopeKey = scopeKey,
                    KernelGrantId = mutation.GrantId,
                    Status = "Active",
                    EffectiveImmediately = mutation.EffectiveImmediately,
                    PropagationLatencyMs = mutation.PropagationLatencyMs,
                    SignatureReceiptId = signature.SignatureId.ToString("D"),
                    AuditBlockHash = audit.BlockHash,
                    RecordedAtUtc = recordedAtUtc,
                    CreatedAt = recordedAtUtc.UtcDateTime,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = reason,
                    VersionIndex = 1,
                };
                await _db.DoaAssignmentRecords.AddAsync(record, ct).ConfigureAwait(false);
                return MapToReceipt(record);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await TryCompensateFailedGrantAsync(
                request,
                caller.ActorId,
                assignee,
                capability,
                scopeKey,
                mutation.GrantId,
                "failed Atlas DoA persistence").ConfigureAwait(false);
            throw;
        }
    }

    public async Task<DoaPropagationReceipt> RevokeDelegationAsync(
        GxPCallerContext caller,
        DoaRevocationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        ValidateScopeIds(request.StudyKey, request.SiteKey);
        ValidateActorAndCapability(request.AssigneeActorId, request.Capability);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SigningIntent);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string assignee = request.AssigneeActorId.Trim();
        string capability = request.Capability.Trim();
        string? scopeKey = string.IsNullOrWhiteSpace(request.ScopeKey) ? null : request.ScopeKey.Trim();
        string reason = request.ReasonForChange.Trim();

        await EnsureScopeWritableAsync(request.StudyKey, request.SiteKey, cancellationToken).ConfigureAwait(false);

        AtlasDoaAssignmentRecord? latestRecord = await _db.DoaAssignmentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == request.TenantKey
                && r.StudyKey == request.StudyKey
                && r.SiteKey == request.SiteKey
                && r.AssigneeActorId == assignee
                && r.Capability == capability
                && r.ScopeKey == scopeKey)
            .OrderByDescending(static r => r.RecordedAtUtc)
            .ThenByDescending(static r => r.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (latestRecord is null)
        {
            throw new AtlasDoaGrantNotFoundException(
                $"No Delegation of Authority grant exists for actor '{assignee}' and capability '{capability}'.",
                alreadyRevoked: false);
        }

        if (!string.Equals(latestRecord.Status, "Active", StringComparison.OrdinalIgnoreCase))
        {
            throw new AtlasDoaGrantNotFoundException(
                $"Delegation of Authority for actor '{assignee}' and capability '{capability}' is already revoked.",
                alreadyRevoked: true);
        }

        Guid recordId = Guid.CreateVersion7();
        DateTimeOffset recordedAtUtc = _clock.UtcNow;
        string digest = ComputeRecordDigest(recordId, request.TenantKey, request.StudyKey, request.SiteKey, assignee, capability, scopeKey, "Revoked");

        Guid? revokedKernelGrantId;
        bool effectiveImmediately;
        double propagationLatencyMs;
        bool legacyRevoked = false;

        if (latestRecord.KernelGrantId is { } activeKernelGrantId && activeKernelGrantId != Guid.Empty)
        {
            GxPAuthorityMutationResult mutation = await _authorityMutationPort
                .RevokeAsync(
                    new GxPAuthorityRevokeRequest(
                        request.TenantKey,
                        caller.ActorId,
                        assignee,
                        capability,
                        activeKernelGrantId,
                        scopeKey,
                        reason,
                        IdempotencyKey: $"atlas-doa-revoke:{activeKernelGrantId:D}"),
                    cancellationToken)
                .ConfigureAwait(false);
            revokedKernelGrantId = activeKernelGrantId;
            effectiveImmediately = mutation.EffectiveImmediately;
            propagationLatencyMs = mutation.PropagationLatencyMs;
        }
        else
        {
            (effectiveImmediately, propagationLatencyMs) = await RevokeLegacyAuthorityAsync(
                request.TenantKey,
                assignee,
                capability,
                scopeKey,
                cancellationToken).ConfigureAwait(false);
            revokedKernelGrantId = null;
            legacyRevoked = true;
        }

        // Zero grant fabrication: never re-grant authority if Atlas persistence or audit fails after revocation.
        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            GxPSignatureReceipt signature = _signatureService.Sign(new GxPSignatureRequest(
                request.TenantKey,
                caller.ActorId,
                request.SignerDisplayName.Trim(),
                request.SigningIntent.Trim(),
                "AtlasDoaAssignmentRecord",
                recordId.ToString("D"),
                1,
                digest,
                reason,
                request.SignatureTokenId));

            string payloadJson = JsonSerializer.Serialize(new
            {
                assignment_record_id = recordId,
                kernel_grant_id = revokedKernelGrantId,
                legacy_authority_store_revoked = legacyRevoked,
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                assignee_actor_id = assignee,
                capability,
                scope_key = scopeKey,
                status = "Revoked",
                effective_immediately = effectiveImmediately,
                propagation_latency_ms = propagationLatencyMs,
                signature_receipt_id = signature.SignatureId,
                signature_token_id = signature.SignatureTokenId,
            });

            GxPAuditChainEntry audit = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "REVOKE_DOA",
                    "AtlasDoaAssignmentRecord",
                    recordId.ToString("D"),
                    reason,
                    payloadJson,
                    recordedAtUtc),
                ct).ConfigureAwait(false);

            var record = new AtlasDoaAssignmentRecord
            {
                Id = recordId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                SiteKey = request.SiteKey,
                AssigneeActorId = assignee,
                Capability = capability,
                ScopeKey = scopeKey,
                KernelGrantId = revokedKernelGrantId,
                Status = "Revoked",
                EffectiveImmediately = effectiveImmediately,
                PropagationLatencyMs = propagationLatencyMs,
                SignatureReceiptId = signature.SignatureId.ToString("D"),
                AuditBlockHash = audit.BlockHash,
                RecordedAtUtc = recordedAtUtc,
                CreatedAt = recordedAtUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = reason,
                VersionIndex = 1,
            };
            await _db.DoaAssignmentRecords.AddAsync(record, ct).ConfigureAwait(false);
            return MapToReceipt(record);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DoaPropagationReceipt>> ListDelegationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty || siteKey.IsEmpty)
        {
            return [];
        }

        List<AtlasDoaAssignmentRecord> records = await _db.DoaAssignmentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && r.SiteKey == siteKey)
            .OrderBy(static r => r.RecordedAtUtc)
            .ThenBy(static r => r.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(MapToReceipt).ToArray();
    }

    private async Task EnsureScopeWritableAsync(
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        CancellationToken cancellationToken)
    {
        bool writable = await _writeLock
            .IsWritableAsync(studyKey.Value.ToString("D"), siteKey.Value.ToString("D"), subjectCode: null, cancellationToken)
            .ConfigureAwait(false);
        if (!writable)
        {
            throw new AtlasClinicalScopeLockedException(
                $"Clinical scope for study '{studyKey}' / site '{siteKey}' is Frozen, Locked, or unavailable for Delegation of Authority mutations.");
        }
    }

    private static DoaPropagationReceipt MapToReceipt(AtlasDoaAssignmentRecord record) =>
        new(
            record.Id,
            record.AssigneeActorId,
            record.Capability,
            record.ScopeKey,
            record.Status,
            record.EffectiveImmediately,
            record.PropagationLatencyMs,
            record.SignatureReceiptId,
            record.AuditBlockHash,
            record.RecordedAtUtc);

    private static void EnsureValidCallerAndTenant(GxPCallerContext caller, ClinicalTenantId tenantKey)
    {
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Authenticated non-system actor identity is required.");
        }

        if (tenantKey.IsEmpty || caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the target delegation tenant.");
        }
    }

    private static void ValidateScopeIds(ClinicalStudyId studyKey, ClinicalSiteId siteKey)
    {
        if (studyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(studyKey));
        }

        if (siteKey.IsEmpty)
        {
            throw new ArgumentException("SiteKey must be non-empty.", nameof(siteKey));
        }
    }

    private static void ValidateActorAndCapability(string assigneeActorId, string capability)
    {
        if (string.IsNullOrWhiteSpace(assigneeActorId)
            || string.Equals(assigneeActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("AssigneeActorId must be a verified non-system identity.", nameof(assigneeActorId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        if (IsForbiddenAllocateCapability(capability))
        {
            throw new UnauthorizedAccessException(
                $"Atlas delegation cannot grant or access blinding-protected capability '{capability.Trim()}'.");
        }
    }

    private static string ComputeRecordDigest(
        Guid recordId,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        string assignee,
        string capability,
        string? scopeKey,
        string status)
    {
        string raw = $"{recordId:D}|{tenantKey.Value:D}|{studyKey.Value:D}|{siteKey.Value:D}|{assignee}|{capability}|{scopeKey ?? string.Empty}|{status}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(hash);
    }
}
