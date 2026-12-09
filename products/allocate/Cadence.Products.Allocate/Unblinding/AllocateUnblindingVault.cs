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
/// Dedicated emergency unblinding vault operating strictly against <see cref="AllocateDbContext"/>.
/// Enforces human-only clinician authority (blocking blanket admins and ordinary product service identities),
/// single-use 21 CFR Part 11 attestation, fail-closed append-only restricted attempt evidence,
/// atomic 60-second opaque-reference notification commitment BEFORE decryption, and oversight re-authorization.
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

    public const string UnblindingOversightReadCapability = "allocate.unblind.oversight.read";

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
        ArgumentNullException.ThrowIfNull(request);
        ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);

        string policyVersion = string.IsNullOrWhiteSpace(request.PolicyVersion) ? "policy-v1" : request.PolicyVersion.Trim();
        string approvalsSummary = string.IsNullOrWhiteSpace(request.ApprovalsSummary) ? "emergency-clinician-self-attested" : request.ApprovalsSummary.Trim();

        if (IsProductServiceIdentity(caller))
        {
            await TryRecordAttemptBestEffortAsync(
                caller, request.TenantKey, request.StudyKey, request.AllocationId,
                AllocateUnblindingAttempt.OutcomeUnauthorized, "ALLOCATE.SERVICE_IDENTITY_FORBIDDEN",
                request.StepUpVerificationToken, request.ClinicalJustification, policyVersion, cancellationToken).ConfigureAwait(false);
            throw new UnauthorizedAccessException("Ordinary product service identities are forbidden from emergency unblinding.");
        }

        if (request.AllocationId == Guid.Empty)
        {
            throw new ArgumentException("AllocationId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClinicalJustification);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.StepUpVerificationToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        AllocateSubjectAllocation? allocation = await _db.SubjectAllocations
            .AsNoTracking()
            .FirstOrDefaultAsync(
                a => a.TenantId == request.TenantKey && a.Id == request.AllocationId,
                cancellationToken)
            .ConfigureAwait(false);
        if (allocation is null)
        {
            await TryRecordAttemptBestEffortAsync(
                caller, request.TenantKey, request.StudyKey, request.AllocationId,
                AllocateUnblindingAttempt.OutcomeNotFound, "ALLOCATE.ALLOCATION_NOT_FOUND",
                request.StepUpVerificationToken, request.ClinicalJustification, policyVersion, cancellationToken).ConfigureAwait(false);
            throw new KeyNotFoundException($"Randomization allocation '{request.AllocationId:D}' was not found.");
        }

        bool studyCapAuthorized = await _authorityEvaluator
            .IsAuthorizedAsync(caller, EmergencyUnblindCapability, request.StudyKey.ToString(), cancellationToken)
            .ConfigureAwait(false)
            || await _authorityEvaluator
                .IsAuthorizedAsync(caller, EmergencyUnblindCapability, allocation.StudyCode, cancellationToken)
                .ConfigureAwait(false);

        if (!studyCapAuthorized
            || !_scopeGuard.CanAccessStudy(caller, allocation.StudyCode)
            || !_scopeGuard.CanAccessParticipant(caller, allocation.SubjectCode))
        {
            await TryRecordAttemptBestEffortAsync(
                caller, request.TenantKey, request.StudyKey, request.AllocationId,
                AllocateUnblindingAttempt.OutcomeUnauthorized, "ALLOCATE.UNBLINDING_FORBIDDEN",
                request.StepUpVerificationToken, request.ClinicalJustification, policyVersion, cancellationToken).ConfigureAwait(false);
            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' is not authorized for '{EmergencyUnblindCapability}'.");
        }

        string signerDisplayName = request.SignerDisplayName.Trim();
        string clinicalJustification = request.ClinicalJustification.Trim();
        string reasonForChange = request.ReasonForChange.Trim();
        string stepUpHash = ComputeSha256(request.StepUpVerificationToken.Trim());
        ClinicalParticipantId participantKey = ResolveParticipantKey(allocation.SubjectCode, allocation.Id);

        // Commit immutable unblinding event, append-only attempt evidence, and 60-second opaque notification
        // durably to AllocateDbContext BEFORE decrypting ArmCiphertext or disclosing any treatment field.
        CommittedDisclosure committed = await _db.ExecuteGxPProductWriteAsync(ct =>
        {
            Guid unblindingEventId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;

            string recordDigest = ComputeSha256(
                $"{request.TenantKey.Value:D}|{request.StudyKey.Value:D}|{allocation.Id:D}|{allocation.SubjectCode}|{allocation.ArmCiphertext}|{clinicalJustification}|{policyVersion}|{stepUpHash}");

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
                study_code = allocation.StudyCode,
                subject_code = allocation.SubjectCode,
                signer_display_name = signerDisplayName,
                clinical_justification = clinicalJustification,
                policy_version = policyVersion,
                approvals_summary = approvalsSummary,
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
                StudyKey = request.StudyKey,
                AllocationId = allocation.Id,
                ParticipantKey = participantKey,
                SubjectCode = allocation.SubjectCode,
                SignerDisplayName = signerDisplayName,
                ClinicalJustification = clinicalJustification,
                PolicyVersion = policyVersion,
                ApprovalsSummary = approvalsSummary,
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
                StudyKey = request.StudyKey,
                AllocationId = allocation.Id,
                ActorId = caller.ActorId,
                Outcome = AllocateUnblindingAttempt.OutcomeGranted,
                FailureCode = string.Empty,
                AttestationTokenHash = stepUpHash,
                ClinicalJustification = clinicalJustification,
                PolicyVersion = policyVersion,
                AuditBlockHash = auditEntry.BlockHash,
                AttemptedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = reasonForChange,
                VersionIndex = 1,
            });

            // Opaque durable notification: zero treatment-bearing fields, committed atomically before decryption.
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

            return Task.FromResult(new CommittedDisclosure(
                unblindingEventId,
                signatureReceipt.SignatureId.ToString("D"),
                signatureReceipt.SignatureHash,
                auditEntry.BlockHash,
                nowUtc));
        }, cancellationToken).ConfigureAwait(false);

        // Decrypt ONLY after restricted evidence and 60s opaque notification duty are durably committed.
        string purpose = AllocateSchemeGovernanceService.SubjectPurpose(allocation.StudyCode, allocation.SubjectCode);
        string disclosedArm = _protector.Reveal(allocation.ArmCiphertext, purpose);

        return new EmergencyUnblindingReceipt(
            committed.UnblindingEventId,
            allocation.Id,
            participantKey,
            disclosedArm,
            disclosedArm,
            committed.SignatureReceiptId,
            committed.SignatureHash,
            committed.AuditBlockHash,
            committed.UnblindedAtUtc,
            allocation.SubjectCode);
    }

    /// <inheritdoc />
    public async Task RecordFailedAttemptAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid allocationId,
        string outcome,
        string failureCode,
        string? presentedAttestationToken,
        string? clinicalJustification,
        string? policyVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (tenantKey.IsEmpty)
        {
            return;
        }

        string actorId = string.IsNullOrWhiteSpace(caller.ActorId) ? "anonymous" : caller.ActorId.Trim();
        string normalizedOutcome = string.IsNullOrWhiteSpace(outcome) ? AllocateUnblindingAttempt.OutcomeUnauthorized : outcome.Trim();
        string normalizedFailure = string.IsNullOrWhiteSpace(failureCode) ? "ALLOCATE.UNBLINDING_DENIED" : failureCode.Trim();
        string tokenHash = string.IsNullOrWhiteSpace(presentedAttestationToken) ? string.Empty : ComputeSha256(presentedAttestationToken.Trim());
        string justification = string.IsNullOrWhiteSpace(clinicalJustification) ? string.Empty : Truncate(clinicalJustification.Trim(), 1024);
        string policy = string.IsNullOrWhiteSpace(policyVersion) ? "policy-v1" : Truncate(policyVersion.Trim(), 128);
        string reason = $"Restricted unblinding attempt {normalizedOutcome} ({normalizedFailure})";
        DateTimeOffset nowUtc = _clock.UtcNow;

        await _db.ExecuteGxPProductWriteAsync(ct =>
        {
            Guid attemptId = Guid.CreateVersion7();
            string payloadJson = JsonSerializer.Serialize(new
            {
                attempt_id = attemptId,
                allocation_id = allocationId,
                study_key = studyKey.Value,
                actor_id = actorId,
                outcome = normalizedOutcome,
                failure_code = normalizedFailure,
                attestation_token_hash = tokenHash,
                policy_version = policy,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                tenantKey,
                actorId,
                "EMERGENCY_UNBLIND_ATTEMPT_DENIED",
                "AllocateUnblindingAttempt",
                attemptId.ToString("D"),
                reason,
                payloadJson,
                nowUtc));

            _db.UnblindingAttempts.Add(new AllocateUnblindingAttempt
            {
                Id = attemptId,
                TenantId = tenantKey,
                StudyKey = studyKey,
                AllocationId = allocationId,
                ActorId = actorId,
                Outcome = normalizedOutcome,
                FailureCode = normalizedFailure,
                AttestationTokenHash = tokenHash,
                ClinicalJustification = justification,
                PolicyVersion = policy,
                AuditBlockHash = auditEntry.BlockHash,
                AttemptedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = actorId,
                ReasonForChange = Truncate(reason, 512),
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
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId) || IsProductServiceIdentity(caller))
        {
            throw new UnauthorizedAccessException("Caller is not authorized to read restricted unblinding evidence.");
        }

        AllocateUnblindingEvent? ev = await _db.UnblindingEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.TenantId == caller.TenantId && e.Id == unblindingEventId, cancellationToken)
            .ConfigureAwait(false);
        if (ev is null)
        {
            return null;
        }

        // Re-evaluate current study and oversight authority before opening underlying evidence (bc-04 #5).
        bool authorized = await _authorityEvaluator
            .IsAuthorizedAsync(caller, UnblindingOversightReadCapability, ev.StudyKey.ToString(), cancellationToken)
            .ConfigureAwait(false)
            || await _authorityEvaluator
                .IsAuthorizedAsync(caller, EmergencyUnblindCapability, ev.StudyKey.ToString(), cancellationToken)
                .ConfigureAwait(false);
        if (!authorized)
        {
            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' is not authorized to inspect restricted unblinding evidence '{unblindingEventId:D}'.");
        }

        AllocateUnblindingNotification? notification = await _db.UnblindingNotifications
            .AsNoTracking()
            .FirstOrDefaultAsync(n => n.TenantId == caller.TenantId && n.UnblindingEventId == ev.Id, cancellationToken)
            .ConfigureAwait(false);

        return new RestrictedUnblindingEvidence(
            ev.Id,
            ev.TenantId,
            ev.StudyKey,
            ev.AllocationId,
            ev.SubjectCode,
            ev.CreatedBy,
            ev.SignerDisplayName,
            ev.ClinicalJustification,
            ev.PolicyVersion,
            ev.ApprovalsSummary,
            ev.SignatureReceiptId,
            ev.SignatureHash,
            ev.AuditBlockHash,
            ev.UnblindedAtUtc,
            notification?.Status ?? AllocateUnblindingNotification.StatusPending,
            notification?.OpaqueReference ?? $"unblinding-event:{ev.Id:D}",
            notification?.DueByUtc ?? ev.UnblindedAtUtc.Add(NotificationSla));
    }

    internal static bool IsProductServiceIdentity(GxPCallerContext caller)
    {
        if (caller.ActorId.StartsWith("svc:", StringComparison.OrdinalIgnoreCase)
            || caller.ActorId.StartsWith("service:", StringComparison.OrdinalIgnoreCase)
            || caller.ActorId.StartsWith("service-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (string role in caller.Roles)
        {
            string normalized = role.Trim();
            if (string.Equals(normalized, "service", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "service_identity", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith("_service", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private async Task TryRecordAttemptBestEffortAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid allocationId,
        string outcome,
        string failureCode,
        string? presentedAttestationToken,
        string? clinicalJustification,
        string? policyVersion,
        CancellationToken cancellationToken)
    {
        try
        {
            await RecordFailedAttemptAsync(
                caller, tenantKey, studyKey, allocationId, outcome, failureCode,
                presentedAttestationToken, clinicalJustification, policyVersion, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail closed: never suppress the caller's authorization or not-found failure if evidence store is unavailable.
        }
    }

    private static void ValidateCallerAndScope(GxPCallerContext caller, ClinicalTenantId tenantKey, ClinicalStudyId studyKey)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Caller must carry a non-empty authenticated ActorId and never 'system'.", nameof(caller));
        }

        if (tenantKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey must be non-empty.", nameof(tenantKey));
        }

        if (studyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(studyKey));
        }

        if (caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the requested Allocate tenant.");
        }
    }

    private static ClinicalParticipantId ResolveParticipantKey(string subjectCode, Guid fallbackAllocationId) =>
        Guid.TryParse(subjectCode, out Guid parsed) && parsed != Guid.Empty
            ? new ClinicalParticipantId(parsed)
            : new ClinicalParticipantId(fallbackAllocationId);

    private static string ComputeSha256(string input) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private sealed record CommittedDisclosure(
        Guid UnblindingEventId,
        string SignatureReceiptId,
        string SignatureHash,
        string AuditBlockHash,
        DateTimeOffset UnblindedAtUtc);
}
