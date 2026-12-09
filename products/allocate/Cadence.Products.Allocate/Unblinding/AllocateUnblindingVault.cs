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
/// Dedicated emergency unblinding vault operating against the unified governed allocation store
/// (<see cref="AllocateSubjectAllocation"/>). Enforces explicit restricted clinician authority
/// (blocking blanket admins and ordinary product service identities), single-use attestation replay protection,
/// append-only restricted attempt evidence, atomic 60-second opaque safety notification commitment prior to
/// decryption, and authority-rechecked oversight evidence inspection.
/// </summary>
public sealed class AllocateUnblindingVault(
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    IGxPESignatureService signatureService,
    IGxPAuthorityEvaluator authorityEvaluator,
    IGxPScopeGuard scopeGuard,
    AllocateDbContext db,
    IAllocationProtector protector) : IAllocateUnblindingVault
{
    public const string EmergencyUnblindCapability = "allocate.unblind.emergency";

    public const string OversightEvidenceCapability = "allocate.unblind.oversight";

    public static readonly TimeSpan NotificationSla = TimeSpan.FromSeconds(60);

    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPAuthorityEvaluator _authorityEvaluator = authorityEvaluator ?? throw new ArgumentNullException(nameof(authorityEvaluator));
    private readonly IGxPScopeGuard _scopeGuard = scopeGuard ?? throw new ArgumentNullException(nameof(scopeGuard));
    private readonly AllocateDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IAllocationProtector _protector = protector ?? throw new ArgumentNullException(nameof(protector));

    /// <inheritdoc />
    public async Task<EmergencyUnblindingReceipt> ExecuteEmergencyUnblindingAsync(
        GxPCallerContext caller,
        EmergencyUnblindingRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        ValidateHumanCallerAndTenant(caller, request.TenantKey);

        string studyCode = string.IsNullOrWhiteSpace(request.StudyCode) ? string.Empty : request.StudyCode.Trim();
        string policyVersion = string.IsNullOrWhiteSpace(request.PolicyVersion) ? "v1" : request.PolicyVersion.Trim();
        string? tokenForHash = string.IsNullOrWhiteSpace(request.StepUpVerificationToken)
            ? null
            : request.StepUpVerificationToken.Trim();

        bool authorized = !string.IsNullOrWhiteSpace(studyCode)
            && _scopeGuard.CanAccessStudy(caller, studyCode)
            && await _authorityEvaluator
                .IsAuthorizedAsync(caller, EmergencyUnblindCapability, studyCode, cancellationToken)
                .ConfigureAwait(false);
        if (!authorized)
        {
            await TryRecordFailedAttemptAsync(
                caller,
                studyCode,
                request.AllocationId == Guid.Empty ? null : request.AllocationId,
                AllocateUnblindingAttempt.DecisionDeniedAuthority,
                $"Caller '{caller.ActorId}' lacks restricted authority for '{EmergencyUnblindCapability}'.",
                tokenForHash,
                policyVersion,
                cancellationToken).ConfigureAwait(false);

            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' is not authorized for '{EmergencyUnblindCapability}'.");
        }

        if (request.AllocationId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.SignerDisplayName)
            || string.IsNullOrWhiteSpace(request.ClinicalJustification)
            || string.IsNullOrWhiteSpace(request.StepUpVerificationToken)
            || string.IsNullOrWhiteSpace(request.ReasonForChange))
        {
            await TryRecordFailedAttemptAsync(
                caller,
                studyCode,
                request.AllocationId == Guid.Empty ? null : request.AllocationId,
                AllocateUnblindingAttempt.DecisionDeniedInvalidRequest,
                "Emergency unblinding request failed validation (missing allocation, signer, justification, attestation, or reason).",
                tokenForHash,
                policyVersion,
                cancellationToken).ConfigureAwait(false);

            ValidateRequestFields(request);
        }

        string signerDisplayName = request.SignerDisplayName.Trim();
        string clinicalJustification = request.ClinicalJustification.Trim();
        string reasonForChange = request.ReasonForChange.Trim();
        string stepUpHash = ComputeSha256(request.StepUpVerificationToken.Trim());

        bool replayedToken = await _db.UnblindingAttempts
            .AsNoTracking()
            .AnyAsync(
                a => a.TenantId == request.TenantKey && a.AttestationTokenHash == stepUpHash,
                cancellationToken)
            .ConfigureAwait(false);
        if (replayedToken)
        {
            await RecordFailedAttemptAsync(
                caller,
                studyCode,
                request.AllocationId,
                AllocateUnblindingAttempt.DecisionDeniedReplay,
                "Single-use emergency unblinding attestation token replay rejected.",
                request.StepUpVerificationToken,
                cancellationToken).ConfigureAwait(false);

            throw new UnauthorizedAccessException("Emergency unblinding attestation token has already been consumed.");
        }

        // Atomically commit the immutable unblinding event, append-only attempt evidence, and durable 60-second
        // opaque safety notification BEFORE decrypting or disclosing the treatment arm.
        CommittedDisclosure committed = await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AllocateSubjectAllocation allocation = await _db.SubjectAllocations
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    a => a.TenantId == request.TenantKey
                        && a.StudyCode == studyCode
                        && a.Id == request.AllocationId,
                    ct)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Randomization allocation '{request.AllocationId:D}' was not found.");

            if (!_scopeGuard.CanAccessParticipant(caller, allocation.SubjectCode))
            {
                throw new UnauthorizedAccessException(
                    $"Caller '{caller.ActorId}' is not authorized to access participant '{allocation.SubjectCode}'.");
            }

            Guid unblindingEventId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;
            ClinicalStudyId studyKey = DeriveDeterministicStudyKey(studyCode);
            ClinicalParticipantId participantKey = DeriveDeterministicParticipantKey(studyCode, allocation.SubjectCode);

            // Bind the Part 11 signature to the encrypted arm ciphertext so zero decryption occurs before commit.
            string recordDigest = ComputeSha256(
                $"{request.TenantKey.Value:D}|{studyCode}|{allocation.Id:D}|{allocation.SubjectCode}|{allocation.ArmCiphertext}|{clinicalJustification}|{policyVersion}|{stepUpHash}");

            GxPSignatureReceipt signatureReceipt = _signatureService.Sign(new GxPSignatureRequest(
                request.TenantKey,
                caller.ActorId,
                signerDisplayName,
                EmergencyUnblindCapability,
                "AllocateUnblindingEvent",
                unblindingEventId.ToString("D"),
                1,
                recordDigest,
                reasonForChange));

            string payloadJson = JsonSerializer.Serialize(new
            {
                unblinding_event_id = unblindingEventId,
                allocation_id = allocation.Id,
                study_code = studyCode,
                subject_code = allocation.SubjectCode,
                signer_display_name = signerDisplayName,
                clinical_justification = clinicalJustification,
                policy_version = policyVersion,
                step_up_token_hash = stepUpHash,
                signature_receipt_id = signatureReceipt.SignatureId,
                signature_hash = signatureReceipt.SignatureHash,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "EMERGENCY_UNBLIND",
                "AllocateUnblindingEvent",
                unblindingEventId.ToString("D"),
                reasonForChange,
                payloadJson,
                nowUtc));

            _db.UnblindingEvents.Add(new AllocateUnblindingEvent
            {
                Id = unblindingEventId,
                TenantId = request.TenantKey,
                StudyKey = studyKey,
                StudyCode = studyCode,
                AllocationId = allocation.Id,
                ParticipantKey = participantKey,
                SubjectCode = allocation.SubjectCode,
                SignerDisplayName = signerDisplayName,
                ClinicalJustification = clinicalJustification,
                PolicyVersion = policyVersion,
                SignatureReceiptId = signatureReceipt.SignatureId.ToString("D"),
                SignatureHash = signatureReceipt.SignatureHash,
                AuditBlockHash = auditEntry.BlockHash,
                UnblindedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = reasonForChange,
                VersionIndex = 1,
            });

            _db.UnblindingAttempts.Add(new AllocateUnblindingAttempt
            {
                Id = Guid.CreateVersion7(),
                TenantId = request.TenantKey,
                StudyCode = studyCode,
                AllocationId = allocation.Id,
                SubjectCode = allocation.SubjectCode,
                ActorId = caller.ActorId,
                Decision = AllocateUnblindingAttempt.DecisionGranted,
                FailureReason = null,
                AttestationTokenHash = stepUpHash,
                ClinicalJustification = clinicalJustification,
                PolicyVersion = policyVersion,
                AttemptedAtUtc = nowUtc,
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
                StudyKey = studyKey,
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

            return new CommittedDisclosure(
                unblindingEventId,
                allocation.Id,
                allocation.StudyCode,
                allocation.SubjectCode,
                allocation.ArmCiphertext,
                allocation.KitNumber,
                signatureReceipt.SignatureId.ToString("D"),
                signatureReceipt.SignatureHash,
                auditEntry.BlockHash,
                nowUtc);
        }, cancellationToken).ConfigureAwait(false);

        // Decrypt ONLY after restricted evidence and 60-second opaque notification have durably committed.
        string disclosedArm = _protector.Reveal(
            committed.ArmCiphertext,
            AllocateSchemeGovernanceService.SubjectPurpose(committed.StudyCode, committed.SubjectCode));

        return new EmergencyUnblindingReceipt(
            committed.UnblindingEventId,
            committed.AllocationId,
            committed.StudyCode,
            committed.SubjectCode,
            disclosedArm,
            committed.KitNumber,
            committed.SignatureReceiptId,
            committed.SignatureHash,
            committed.AuditBlockHash,
            committed.UnblindedAtUtc);
    }

    /// <inheritdoc />
    public async Task RecordFailedAttemptAsync(
        GxPCallerContext caller,
        string? studyCode,
        Guid? allocationId,
        string decision,
        string failureReason,
        string? attestationTokenId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentException.ThrowIfNullOrWhiteSpace(decision);
        ArgumentException.ThrowIfNullOrWhiteSpace(failureReason);

        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return;
        }

        string normalizedStudy = string.IsNullOrWhiteSpace(studyCode) ? "UNKNOWN" : studyCode.Trim();
        string sanitizedReason = failureReason.Trim();
        if (sanitizedReason.Length > 500)
        {
            sanitizedReason = sanitizedReason[..500];
        }

        string? tokenHash = string.IsNullOrWhiteSpace(attestationTokenId)
            ? null
            : ComputeSha256(attestationTokenId.Trim());
        DateTimeOffset nowUtc = _clock.UtcNow;

        await _db.ExecuteGxPProductWriteAsync(ct =>
        {
            _db.UnblindingAttempts.Add(new AllocateUnblindingAttempt
            {
                Id = Guid.CreateVersion7(),
                TenantId = caller.TenantId,
                StudyCode = normalizedStudy,
                AllocationId = allocationId,
                SubjectCode = null,
                ActorId = caller.ActorId.Trim(),
                Decision = decision.Trim(),
                FailureReason = sanitizedReason,
                AttestationTokenHash = tokenHash,
                ClinicalJustification = null,
                PolicyVersion = "v1",
                AttemptedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = $"Recorded emergency unblinding attempt ({decision.Trim()})",
                VersionIndex = 1,
            });
            return Task.FromResult(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RestrictedUnblindingEvidence?> GetRestrictedEvidenceAsync(
        GxPCallerContext caller,
        Guid unblindingEventId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId) || unblindingEventId == Guid.Empty)
        {
            return null;
        }

        AllocateUnblindingEvent? ev = await _db.UnblindingEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(
                e => e.TenantId == caller.TenantId && e.Id == unblindingEventId,
                cancellationToken)
            .ConfigureAwait(false);
        if (ev is null)
        {
            return null;
        }

        // Re-evaluate current study and oversight authority on every evidence read (bc-04-blinding.md #5).
        bool hasAuthority = !caller.IsParticipant
            && _scopeGuard.CanAccessStudy(caller, ev.StudyCode)
            && (await _authorityEvaluator.IsAuthorizedAsync(caller, OversightEvidenceCapability, ev.StudyCode, cancellationToken).ConfigureAwait(false)
                || await _authorityEvaluator.IsAuthorizedAsync(caller, EmergencyUnblindCapability, ev.StudyCode, cancellationToken).ConfigureAwait(false));
        if (!hasAuthority)
        {
            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' lacks current oversight authority to inspect unblinding evidence for study '{ev.StudyCode}'.");
        }

        AllocateUnblindingNotification? notification = await _db.UnblindingNotifications
            .AsNoTracking()
            .FirstOrDefaultAsync(
                n => n.TenantId == caller.TenantId && n.UnblindingEventId == ev.Id,
                cancellationToken)
            .ConfigureAwait(false);

        return new RestrictedUnblindingEvidence(
            ev.Id,
            ev.AllocationId,
            ev.StudyCode,
            ev.SubjectCode,
            ev.CreatedBy,
            ev.SignerDisplayName,
            ev.ClinicalJustification,
            ev.PolicyVersion,
            ev.SignatureReceiptId,
            ev.SignatureHash,
            ev.AuditBlockHash,
            notification?.Status ?? "Unknown",
            notification?.DueByUtc,
            ev.UnblindedAtUtc);
    }

    private async Task TryRecordFailedAttemptAsync(
        GxPCallerContext caller,
        string? studyCode,
        Guid? allocationId,
        string decision,
        string failureReason,
        string? attestationTokenId,
        string policyVersion,
        CancellationToken cancellationToken)
    {
        try
        {
            if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId))
            {
                return;
            }

            string normalizedStudy = string.IsNullOrWhiteSpace(studyCode) ? "UNKNOWN" : studyCode.Trim();
            string? tokenHash = string.IsNullOrWhiteSpace(attestationTokenId)
                ? null
                : ComputeSha256(attestationTokenId.Trim());
            DateTimeOffset nowUtc = _clock.UtcNow;

            await _db.ExecuteGxPProductWriteAsync(ct =>
            {
                _db.UnblindingAttempts.Add(new AllocateUnblindingAttempt
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = caller.TenantId,
                    StudyCode = normalizedStudy,
                    AllocationId = allocationId,
                    SubjectCode = null,
                    ActorId = caller.ActorId.Trim(),
                    Decision = decision,
                    FailureReason = failureReason.Length > 500 ? failureReason[..500] : failureReason,
                    AttestationTokenHash = tokenHash,
                    ClinicalJustification = null,
                    PolicyVersion = policyVersion,
                    AttemptedAtUtc = nowUtc,
                    CreatedAt = nowUtc.UtcDateTime,
                    CreatedBy = caller.ActorId.Trim(),
                    ReasonForChange = $"Recorded emergency unblinding attempt ({decision})",
                    VersionIndex = 1,
                });
                return Task.FromResult(true);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail closed: callers still receive the denial exception and zero treatment data.
        }
    }

    private static void ValidateHumanCallerAndTenant(GxPCallerContext caller, ClinicalTenantId tenantKey)
    {
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Caller must carry a non-empty authenticated human ActorId and never 'system'.", nameof(caller));
        }

        if (caller.IsParticipant)
        {
            throw new UnauthorizedAccessException("Participants are strictly prohibited from emergency unblinding.");
        }

        if (tenantKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey must be non-empty.", nameof(tenantKey));
        }

        if (caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the requested Allocate tenant.");
        }
    }

    private static void ValidateRequestFields(EmergencyUnblindingRequest request)
    {
        if (request.AllocationId == Guid.Empty)
        {
            throw new ArgumentException("AllocationId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.StudyCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClinicalJustification);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.StepUpVerificationToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);
    }

    private static ClinicalStudyId DeriveDeterministicStudyKey(string studyCode)
    {
        if (Guid.TryParse(studyCode, out Guid parsed) && parsed != Guid.Empty)
        {
            return new ClinicalStudyId(parsed);
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"cadence:study:{studyCode}"));
        return new ClinicalStudyId(new Guid(hash.AsSpan(0, 16)));
    }

    private static ClinicalParticipantId DeriveDeterministicParticipantKey(string studyCode, string subjectCode)
    {
        if (Guid.TryParse(subjectCode, out Guid parsed) && parsed != Guid.Empty)
        {
            return new ClinicalParticipantId(parsed);
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"cadence:subject:{studyCode}:{subjectCode}"));
        return new ClinicalParticipantId(new Guid(hash.AsSpan(0, 16)));
    }

    private static string ComputeSha256(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }

    private sealed record CommittedDisclosure(
        Guid UnblindingEventId,
        Guid AllocationId,
        string StudyCode,
        string SubjectCode,
        string ArmCiphertext,
        string? KitNumber,
        string SignatureReceiptId,
        string SignatureHash,
        string AuditBlockHash,
        DateTimeOffset UnblindedAtUtc);
}
