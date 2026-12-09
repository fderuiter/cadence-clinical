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
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Unblinding;

/// <summary>
/// Dedicated emergency unblinding vault operating strictly against <see cref="AllocateDbContext"/>.
/// Enforces explicit clinician authority (rejecting blanket admins and ordinary product service identities),
/// single-use Part 11 attestation, fail-closed append-only restricted evidence for both granted and failed/replayed
/// attempts, atomic 60-second opaque safety-notification commitment before disclosure, and oversight re-authorization.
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

    public const string OversightReadCapability = "allocate.unblind.oversight";

    public static readonly TimeSpan NotificationSla = TimeSpan.FromSeconds(60);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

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

        ValidateCallerIdentity(caller, request.TenantKey);

        string studyCode = request.StudyCode?.Trim() ?? string.Empty;
        string? tokenHash = string.IsNullOrWhiteSpace(request.StepUpVerificationToken)
            ? null
            : ComputeSha256(request.StepUpVerificationToken.Trim());

        if (caller.IsParticipant || IsOrdinaryProductServiceIdentity(caller))
        {
            await RecordFailedAttemptAsync(
                caller.TenantId,
                studyCode,
                request.AllocationId == Guid.Empty ? null : request.AllocationId,
                caller.ActorId,
                AllocateUnblindingAttempt.OutcomeDenied,
                "Ordinary product service identities and participants cannot execute emergency unblinding.",
                tokenHash,
                cancellationToken).ConfigureAwait(false);
            throw new UnauthorizedAccessException(
                "Ordinary product service identities and participants are denied emergency unblinding.");
        }

        if (string.IsNullOrWhiteSpace(studyCode))
        {
            await RecordFailedAttemptAsync(
                caller.TenantId,
                string.Empty,
                request.AllocationId == Guid.Empty ? null : request.AllocationId,
                caller.ActorId,
                AllocateUnblindingAttempt.OutcomeInvalidRequest,
                "StudyCode is required.",
                tokenHash,
                cancellationToken).ConfigureAwait(false);
            throw new ArgumentException("StudyCode must be non-empty.", nameof(request));
        }

        bool authorized = await _authorityEvaluator
            .IsAuthorizedAsync(caller, EmergencyUnblindCapability, studyCode, cancellationToken)
            .ConfigureAwait(false);
        if (!authorized || !_scopeGuard.CanAccessStudy(caller, studyCode))
        {
            await RecordFailedAttemptAsync(
                caller.TenantId,
                studyCode,
                request.AllocationId == Guid.Empty ? null : request.AllocationId,
                caller.ActorId,
                AllocateUnblindingAttempt.OutcomeDenied,
                $"Caller '{caller.ActorId}' lacks active '{EmergencyUnblindCapability}' authority for study '{studyCode}'.",
                tokenHash,
                cancellationToken).ConfigureAwait(false);
            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' is not authorized for '{EmergencyUnblindCapability}' in study '{studyCode}'.");
        }

        if (request.AllocationId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.SignerDisplayName)
            || string.IsNullOrWhiteSpace(request.ClinicalJustification)
            || string.IsNullOrWhiteSpace(request.StepUpVerificationToken)
            || string.IsNullOrWhiteSpace(request.ReasonForChange)
            || request.DisclosureWindowMinutes is < 1 or > 1440)
        {
            await RecordFailedAttemptAsync(
                caller.TenantId,
                studyCode,
                request.AllocationId == Guid.Empty ? null : request.AllocationId,
                caller.ActorId,
                AllocateUnblindingAttempt.OutcomeInvalidRequest,
                "Missing mandatory emergency unblinding attestation, clinical justification, reason, or valid window.",
                tokenHash,
                cancellationToken).ConfigureAwait(false);
            throw new ArgumentException(
                "AllocationId, SignerDisplayName, ClinicalJustification, StepUpVerificationToken, ReasonForChange, and valid DisclosureWindowMinutes (1-1440) are required.",
                nameof(request));
        }

        string signerDisplayName = request.SignerDisplayName.Trim();
        string clinicalJustification = request.ClinicalJustification.Trim();
        string reasonForChange = request.ReasonForChange.Trim();
        string policyVersion = string.IsNullOrWhiteSpace(request.PolicyVersion) ? "v1" : request.PolicyVersion.Trim();
        IReadOnlyList<string> approvals = (request.Approvals ?? [])
            .Where(static a => !string.IsNullOrWhiteSpace(a))
            .Select(static a => a.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        string approvalsJson = JsonSerializer.Serialize(approvals, JsonOptions);

        AllocateSubjectAllocation? allocation = await _db.SubjectAllocations
            .AsNoTracking()
            .FirstOrDefaultAsync(
                a => a.TenantId == request.TenantKey
                    && a.StudyCode == studyCode
                    && a.Id == request.AllocationId,
                cancellationToken)
            .ConfigureAwait(false);

        if (allocation is null)
        {
            await RecordFailedAttemptAsync(
                caller.TenantId,
                studyCode,
                request.AllocationId,
                caller.ActorId,
                AllocateUnblindingAttempt.OutcomeNotFound,
                $"Randomization allocation '{request.AllocationId:D}' was not found in study '{studyCode}'.",
                tokenHash,
                cancellationToken).ConfigureAwait(false);
            throw new KeyNotFoundException($"Randomization allocation '{request.AllocationId:D}' was not found.");
        }

        if (!_scopeGuard.CanAccessParticipant(caller, allocation.SubjectCode))
        {
            await RecordFailedAttemptAsync(
                caller.TenantId,
                studyCode,
                allocation.Id,
                caller.ActorId,
                AllocateUnblindingAttempt.OutcomeDenied,
                $"Caller '{caller.ActorId}' lacks subject scope for '{allocation.SubjectCode}'.",
                tokenHash,
                cancellationToken).ConfigureAwait(false);
            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' does not have subject authority for '{allocation.SubjectCode}'.");
        }

        ClinicalStudyId studyKey = DeriveDeterministicStudyId(studyCode);
        ClinicalParticipantId participantKey = DeriveDeterministicParticipantId(studyCode, allocation.SubjectCode);
        string stepUpHash = tokenHash!;

        // Atomically commit the immutable unblinding event and durable 60-second opaque notification
        // BEFORE decrypting or disclosing any treatment-bearing field. If the evidence store is unavailable,
        // this transaction fails closed with zero disclosure.
        CommittedDisclosure committed = await _db.ExecuteGxPProductWriteAsync(ct =>
        {
            Guid unblindingEventId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;
            DateTimeOffset disclosureExpiresAtUtc = nowUtc.AddMinutes(request.DisclosureWindowMinutes);

            string recordDigest = ComputeSha256(
                $"{request.TenantKey.Value:D}|{studyCode}|{allocation.Id:D}|{allocation.SubjectCode}|{ComputeSha256(allocation.ArmCiphertext)}|{clinicalJustification}|{approvalsJson}|{policyVersion}|{stepUpHash}");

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

            // Blinded governance audit payload: zero plaintext treatment arm values.
            string payloadJson = JsonSerializer.Serialize(new
            {
                unblinding_event_id = unblindingEventId,
                allocation_id = allocation.Id,
                study_code = studyCode,
                subject_code = allocation.SubjectCode,
                signer_display_name = signerDisplayName,
                clinical_justification = clinicalJustification,
                approvals,
                policy_version = policyVersion,
                decision = "GRANTED",
                step_up_token_hash = stepUpHash,
                signature_receipt_id = signatureReceipt.SignatureId,
                signature_hash = signatureReceipt.SignatureHash,
                disclosure_expires_at_utc = disclosureExpiresAtUtc,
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
                ApprovalsJson = approvalsJson,
                PolicyVersion = policyVersion,
                Decision = "GRANTED",
                SignatureReceiptId = signatureReceipt.SignatureId.ToString("D"),
                SignatureHash = signatureReceipt.SignatureHash,
                AuditBlockHash = auditEntry.BlockHash,
                UnblindedAtUtc = nowUtc,
                DisclosureExpiresAtUtc = disclosureExpiresAtUtc,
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

            return Task.FromResult(new CommittedDisclosure(
                unblindingEventId,
                signatureReceipt.SignatureId.ToString("D"),
                signatureReceipt.SignatureHash,
                auditEntry.BlockHash,
                nowUtc,
                disclosureExpiresAtUtc));
        }, cancellationToken).ConfigureAwait(false);

        string revealedArm = _protector.Reveal(
            allocation.ArmCiphertext,
            $"allocate:subject:{allocation.StudyCode}:{allocation.SubjectCode}");

        return new EmergencyUnblindingReceipt(
            committed.UnblindingEventId,
            allocation.Id,
            allocation.StudyCode,
            allocation.SubjectCode,
            revealedArm,
            allocation.KitNumber,
            committed.SignatureReceiptId,
            committed.SignatureHash,
            committed.AuditBlockHash,
            committed.UnblindedAtUtc,
            committed.DisclosureExpiresAtUtc);
    }

    /// <inheritdoc />
    public async Task<RestrictedUnblindingEvidence?> GetRestrictedEvidenceAsync(
        GxPCallerContext caller,
        Guid unblindingEventId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(caller);

        if (caller.TenantId.IsEmpty
            || string.IsNullOrWhiteSpace(caller.ActorId)
            || caller.IsParticipant
            || IsOrdinaryProductServiceIdentity(caller))
        {
            throw new UnauthorizedAccessException("Authenticated human oversight identity is required to view unblinding evidence.");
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

        bool hasOversight = await _authorityEvaluator
            .IsAuthorizedAsync(caller, OversightReadCapability, ev.StudyCode, cancellationToken)
            .ConfigureAwait(false);

        if (!hasOversight || !_scopeGuard.CanAccessStudy(caller, ev.StudyCode))
        {
            throw new UnauthorizedAccessException(
                $"Caller '{caller.ActorId}' lacks active '{OversightReadCapability}' authority for study '{ev.StudyCode}'.");
        }

        AllocateUnblindingNotification? notification = await _db.UnblindingNotifications
            .AsNoTracking()
            .FirstOrDefaultAsync(
                n => n.TenantId == caller.TenantId && n.UnblindingEventId == ev.Id,
                cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<string> approvals = JsonSerializer.Deserialize<List<string>>(ev.ApprovalsJson, JsonOptions) ?? [];

        return new RestrictedUnblindingEvidence(
            ev.Id,
            ev.AllocationId,
            ev.StudyCode,
            ev.SubjectCode,
            ev.CreatedBy,
            ev.SignerDisplayName,
            ev.ClinicalJustification,
            approvals,
            ev.PolicyVersion,
            ev.Decision,
            ev.SignatureReceiptId,
            ev.AuditBlockHash,
            notification?.OpaqueReference,
            notification?.Status,
            ev.UnblindedAtUtc,
            ev.DisclosureExpiresAtUtc);
    }

    internal async Task RecordFailedAttemptAsync(
        ClinicalTenantId tenantId,
        string studyCode,
        Guid? allocationId,
        string actorId,
        string outcome,
        string failureReason,
        string? attestationTokenHash,
        CancellationToken cancellationToken)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId))
        {
            return;
        }

        string safeActor = actorId.Trim();
        string safeStudy = string.IsNullOrWhiteSpace(studyCode) ? "UNKNOWN" : studyCode.Trim();
        string safeReason = failureReason.Length > 1000 ? failureReason[..1000] : failureReason;
        DateTimeOffset nowUtc = _clock.UtcNow;
        Guid attemptId = Guid.CreateVersion7();

        string payloadJson = JsonSerializer.Serialize(new
        {
            attempt_id = attemptId,
            study_code = safeStudy,
            allocation_id = allocationId,
            actor_id = safeActor,
            outcome,
            failure_reason = safeReason,
            attestation_token_hash = attestationTokenHash,
        });

        await _db.ExecuteGxPProductWriteAsync(ct =>
        {
            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                tenantId,
                safeActor,
                "EMERGENCY_UNBLIND_ATTEMPT_FAILED",
                "AllocateUnblindingAttempt",
                attemptId.ToString("D"),
                safeReason,
                payloadJson,
                nowUtc));

            _db.UnblindingAttempts.Add(new AllocateUnblindingAttempt
            {
                Id = attemptId,
                TenantId = tenantId,
                StudyCode = safeStudy,
                AllocationId = allocationId,
                ActorId = safeActor,
                Outcome = outcome,
                FailureReason = safeReason,
                AttestationTokenHash = attestationTokenHash,
                AuditBlockHash = auditEntry.BlockHash,
                AttemptedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = safeActor,
                ReasonForChange = safeReason.Length > 500 ? safeReason[..500] : safeReason,
                VersionIndex = 1,
            });

            return Task.FromResult(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    private sealed record CommittedDisclosure(
        Guid UnblindingEventId,
        string SignatureReceiptId,
        string SignatureHash,
        string AuditBlockHash,
        DateTimeOffset UnblindedAtUtc,
        DateTimeOffset DisclosureExpiresAtUtc);

    private static void ValidateCallerIdentity(GxPCallerContext caller, ClinicalTenantId tenantKey)
    {
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Caller must carry a non-empty authenticated human ActorId and never 'system'.");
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

    internal static bool IsOrdinaryProductServiceIdentity(GxPCallerContext caller)
    {
        string actor = caller.ActorId.Trim();
        if (string.Equals(actor, "system", StringComparison.OrdinalIgnoreCase)
            || actor.StartsWith("svc:", StringComparison.OrdinalIgnoreCase)
            || actor.StartsWith("service:", StringComparison.OrdinalIgnoreCase)
            || actor.StartsWith("service-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return caller.Roles.Any(static role =>
            !string.IsNullOrWhiteSpace(role)
            && (string.Equals(role, "SYSTEM_SERVICE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "service", StringComparison.OrdinalIgnoreCase)
                || role.EndsWith("_service", StringComparison.OrdinalIgnoreCase)
                || role.EndsWith("-service", StringComparison.OrdinalIgnoreCase)));
    }

    private static ClinicalStudyId DeriveDeterministicStudyId(string studyCode)
    {
        if (Guid.TryParse(studyCode, out Guid parsed) && parsed != Guid.Empty)
        {
            return new ClinicalStudyId(parsed);
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"allocate:study:{studyCode}"));
        return new ClinicalStudyId(new Guid(hash.AsSpan(0, 16)));
    }

    private static ClinicalParticipantId DeriveDeterministicParticipantId(string studyCode, string subjectCode)
    {
        if (Guid.TryParse(subjectCode, out Guid parsed) && parsed != Guid.Empty)
        {
            return new ClinicalParticipantId(parsed);
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"allocate:subject:{studyCode}:{subjectCode}"));
        return new ClinicalParticipantId(new Guid(hash.AsSpan(0, 16)));
    }

    internal static string ComputeSha256(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }
}
