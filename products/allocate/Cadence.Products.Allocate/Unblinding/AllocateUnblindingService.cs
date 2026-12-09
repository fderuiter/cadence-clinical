using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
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
    IGxPMerkleAuditService auditService,
    IGxPESignatureService signatureService,
    IGxPAuthorityEvaluator authorityEvaluator,
    AllocateDbContext db,
    IAllocationProtector protector) : IAllocateUnblindingService
{
    public const string EmergencyUnblindCapability = "allocate.unblind.emergency";

    public static readonly TimeSpan NotificationSla = TimeSpan.FromSeconds(60);

    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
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

    private static string ComputeSha256(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }
}
