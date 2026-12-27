using System;
using System.Collections.Generic;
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
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Randomization;
using Cadence.Products.Allocate.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Unblinding;

/// <summary>
/// Governed emergency unblinding service enforcing explicit <c>allocate.unblind.emergency</c> authority,
/// step-up verification, clinical justification, 21 CFR Part 11 e-signature, atomic durable persistence of the
/// immutable unblinding event and opaque sponsor notification (60s SLA) before treatment disclosure, and Merkle audit logging.
/// </summary>
public sealed class AllocateUnblindingService(
    IGxPClock clock,
    IGxPMerkleAuditService<AllocateDbContext> auditService,
    IGxPESignatureService signatureService,
    IGxPAuthorityEvaluator authorityEvaluator,
    AllocateDbContext db,
    IAllocationProtector protector) : IAllocateUnblindingService
{
    public const string EmergencyUnblindCapability = "allocate.unblind.emergency";

    public const string EvidenceReadCapability = "allocate.unblind.evidence.read";

    public static readonly TimeSpan NotificationSla = TimeSpan.FromSeconds(60);

    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AllocateDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPAuthorityEvaluator _authorityEvaluator = authorityEvaluator ?? throw new ArgumentNullException(nameof(authorityEvaluator));
    private readonly AllocateDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IAllocationProtector _protector = protector ?? throw new ArgumentNullException(nameof(protector));

    /// <inheritdoc />
    public async Task<EmergencyUnblindingReceipt> ExecuteEmergencyUnblindingAsync(
        GxPCallerContext caller,
        EmergencyUnblindingRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AllocateRandomizationService.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);

        bool authorized = await _authorityEvaluator
            .IsAuthorizedAsync(caller, EmergencyUnblindCapability, request.StudyKey.ToString(), cancellationToken)
            .ConfigureAwait(false);
        if (!authorized)
        {
            await RecordFailedUnblindingAttemptAsync(
                caller,
                request.StudyKey,
                request.AllocationId == Guid.Empty ? null : request.AllocationId,
                "UNAUTHORIZED",
                $"Caller '{caller.ActorId}' is not authorized for '{EmergencyUnblindCapability}'.",
                request.StepUpVerificationToken,
                cancellationToken).ConfigureAwait(false);

            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' is not authorized for '{EmergencyUnblindCapability}'.");
        }

        if (request.AllocationId == Guid.Empty)
        {
            throw new ArgumentException("AllocationId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClinicalJustification);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.StepUpVerificationToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string signerDisplayName = request.SignerDisplayName.Trim();
        string clinicalJustification = request.ClinicalJustification.Trim();
        string reasonForChange = request.ReasonForChange.Trim();
        string stepUpHash = ComputeSha256(request.StepUpVerificationToken.Trim());

        // Atomically commit the immutable unblinding event and durable opaque notification record
        // BEFORE returning the decrypted treatment arm to the caller.
        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AllocateRandomizationAllocation allocation = await _db.RandomizationAllocations
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    a => a.TenantId == request.TenantKey
                        && a.StudyKey == request.StudyKey
                        && a.Id == request.AllocationId,
                    ct)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Randomization allocation '{request.AllocationId:D}' was not found.");

            string purpose = AllocateRandomizationService.BuildArmProtectionPurpose(
                request.TenantKey,
                request.StudyKey,
                allocation.ParticipantKey);
            string decryptedJson = _protector.Reveal(allocation.ArmCiphertext, purpose);
            AllocateRandomizationService.ProtectedArmPayload armPayload =
                JsonSerializer.Deserialize<AllocateRandomizationService.ProtectedArmPayload>(decryptedJson)
                ?? throw new CryptographicException("Decrypted allocation payload was empty or malformed.");

            Guid unblindingEventId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;

            string recordDigest = ComputeSha256(
                $"{request.TenantKey.Value:D}|{request.StudyKey.Value:D}|{allocation.Id:D}|{allocation.ParticipantKey.Value:D}|{armPayload.ArmCode}|{clinicalJustification}|{stepUpHash}");

            GxPSignatureReceipt signatureReceipt = _signatureService.Sign(new GxPSignatureRequest(
                request.TenantKey,
                caller.ActorId,
                signerDisplayName,
                "EMERGENCY_UNBLIND",
                "AllocateUnblindingEvent",
                unblindingEventId.ToString("D"),
                1,
                recordDigest,
                reasonForChange));

            string payloadJson = JsonSerializer.Serialize(new
            {
                unblinding_event_id = unblindingEventId,
                allocation_id = allocation.Id,
                study_key = request.StudyKey.Value,
                participant_key = allocation.ParticipantKey.Value,
                signer_display_name = signerDisplayName,
                clinical_justification = clinicalJustification,
                step_up_token_hash = stepUpHash,
                signature_receipt_id = signatureReceipt.SignatureId,
                signature_hash = signatureReceipt.SignatureHash,
            });

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "EMERGENCY_UNBLIND",
                    "AllocateUnblindingEvent",
                    unblindingEventId.ToString("D"),
                    reasonForChange,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            _db.UnblindingEvents.Add(new AllocateUnblindingEvent
            {
                Id = unblindingEventId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                AllocationId = allocation.Id,
                ParticipantKey = allocation.ParticipantKey,
                SignerDisplayName = signerDisplayName,
                ClinicalJustification = clinicalJustification,
                SignatureReceiptId = signatureReceipt.SignatureId.ToString("D"),
                SignatureHash = signatureReceipt.SignatureHash,
                AuditBlockHash = auditEntry.BlockHash,
                UnblindedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = reasonForChange,
                VersionIndex = 1,
            });

            // Opaque durable notification: zero treatment-bearing fields, committed atomically before disclosure.
            _db.UnblindingNotifications.Add(new AllocateUnblindingNotification
            {
                Id = Guid.CreateVersion7(),
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                UnblindingEventId = unblindingEventId,
                OpaqueReference = $"unblinding-event:{unblindingEventId:D}",
                Status = AllocateUnblindingNotification.StatusPending,
                AttemptCount = 0,
                CommittedAtUtc = nowUtc,
                DueByUtc = nowUtc.Add(NotificationSla),
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = reasonForChange,
                VersionIndex = 1,
            });

            return new EmergencyUnblindingReceipt(
                unblindingEventId,
                allocation.Id,
                allocation.ParticipantKey,
                armPayload.ArmCode,
                armPayload.ArmLabel,
                signatureReceipt.SignatureId.ToString("D"),
                signatureReceipt.SignatureHash,
                auditEntry.BlockHash,
                nowUtc);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task RecordFailedUnblindingAttemptAsync(
        GxPCallerContext caller,
        ClinicalStudyId studyKey,
        Guid? allocationId,
        string outcome,
        string failureDetail,
        string? rawStepUpToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return;
        }

        string normalizedOutcome = string.IsNullOrWhiteSpace(outcome) ? "FAILED" : outcome.Trim();
        if (normalizedOutcome.Length > 64)
        {
            normalizedOutcome = normalizedOutcome[..64];
        }

        string normalizedDetail = string.IsNullOrWhiteSpace(failureDetail) ? "Emergency unblinding attempt rejected." : failureDetail.Trim();
        if (normalizedDetail.Length > 512)
        {
            normalizedDetail = normalizedDetail[..512];
        }

        string? tokenHash = string.IsNullOrWhiteSpace(rawStepUpToken) ? null : ComputeSha256(rawStepUpToken.Trim());
        DateTimeOffset nowUtc = _clock.UtcNow;
        Guid attemptId = Guid.CreateVersion7();

        string payloadJson = JsonSerializer.Serialize(new
        {
            attempt_id = attemptId,
            study_key = studyKey.Value,
            allocation_id = allocationId,
            actor_id = caller.ActorId,
            outcome = normalizedOutcome,
            step_up_token_hash = tokenHash,
        });

        await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    caller.TenantId,
                    caller.ActorId,
                    "EMERGENCY_UNBLIND_FAILED",
                    "AllocateUnblindingAttempt",
                    attemptId.ToString("D"),
                    $"Failed emergency unblinding attempt ({normalizedOutcome})",
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            _db.UnblindingAttempts.Add(new AllocateUnblindingAttempt
            {
                Id = attemptId,
                TenantId = caller.TenantId,
                StudyKey = studyKey,
                AllocationId = allocationId,
                ActorId = caller.ActorId,
                Outcome = normalizedOutcome,
                FailureDetail = normalizedDetail,
                StepUpTokenHash = tokenHash,
                AuditBlockHash = auditEntry.BlockHash,
                AttemptedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = $"Failed emergency unblinding attempt ({normalizedOutcome})",
                VersionIndex = 1,
            });
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RestrictedUnblindingEvidenceSummary> GetRestrictedUnblindingEvidenceAsync(
        GxPCallerContext caller,
        ClinicalStudyId studyKey,
        Guid unblindingEventId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AllocateRandomizationService.ValidateCallerAndScope(caller, caller.TenantId, studyKey);

        if (unblindingEventId == Guid.Empty)
        {
            throw new ArgumentException("UnblindingEventId must be non-empty.", nameof(unblindingEventId));
        }

        string scopeKey = studyKey.ToString();
        bool authorized = await _authorityEvaluator
            .IsAuthorizedAsync(caller, EvidenceReadCapability, scopeKey, cancellationToken)
            .ConfigureAwait(false)
            || await _authorityEvaluator
                .IsAuthorizedAsync(caller, EmergencyUnblindCapability, scopeKey, cancellationToken)
                .ConfigureAwait(false);

        if (!authorized)
        {
            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' lacks current restricted unblinding evidence authority for study '{studyKey}'.");
        }

        AllocateUnblindingEvent ev = await _db.UnblindingEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(
                e => e.TenantId == caller.TenantId
                    && e.StudyKey == studyKey
                    && e.Id == unblindingEventId,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Restricted unblinding event '{unblindingEventId:D}' was not found.");

        return new RestrictedUnblindingEvidenceSummary(
            ev.Id,
            ev.TenantId,
            ev.StudyKey,
            ev.AllocationId,
            ev.ParticipantKey,
            ev.SignerDisplayName,
            ev.ClinicalJustification,
            ev.SignatureReceiptId,
            ev.SignatureHash,
            ev.AuditBlockHash,
            ev.UnblindedAtUtc);
    }

    private static string ComputeSha256(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }
}
