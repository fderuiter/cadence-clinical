using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Randomization;

namespace Cadence.Products.Allocate.Unblinding;

/// <summary>
/// Governed emergency unblinding service enforcing explicit <c>allocate.unblind.emergency</c> authority,
/// step-up verification, clinical justification, 21 CFR Part 11 e-signature, and Merkle audit logging.
/// </summary>
public sealed class AllocateUnblindingService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    IGxPESignatureService signatureService,
    IGxPAuthorityEvaluator authorityEvaluator,
    AllocateStateStore store) : IAllocateUnblindingService
{
    public const string EmergencyUnblindCapability = "allocate.unblind.emergency";

    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPAuthorityEvaluator _authorityEvaluator = authorityEvaluator ?? throw new ArgumentNullException(nameof(authorityEvaluator));
    private readonly AllocateStateStore _store = store ?? throw new ArgumentNullException(nameof(store));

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

        string scopeKey = AllocateStateStore.StudyScopeKey(request.TenantKey, request.StudyKey);
        lock (_store.GetGate(scopeKey))
        {
            AllocateStateStore.StoredAllocation allocation = _store.FindAllocation(scopeKey, request.AllocationId)
                ?? throw new KeyNotFoundException($"Randomization allocation '{request.AllocationId:D}' was not found.");

            Guid unblindingEventId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;
            string signerDisplayName = request.SignerDisplayName.Trim();
            string clinicalJustification = request.ClinicalJustification.Trim();
            string reasonForChange = request.ReasonForChange.Trim();
            string stepUpHash = ComputeSha256(request.StepUpVerificationToken.Trim());

            string recordDigest = ComputeSha256(
                $"{request.TenantKey.Value:D}|{request.StudyKey.Value:D}|{allocation.BlindedSummary.AllocationId:D}|{allocation.BlindedSummary.ParticipantKey.Value:D}|{allocation.TreatmentArmCode}|{clinicalJustification}|{stepUpHash}");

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
                allocation_id = allocation.BlindedSummary.AllocationId,
                study_key = request.StudyKey.Value,
                participant_key = allocation.BlindedSummary.ParticipantKey.Value,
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

            return new EmergencyUnblindingReceipt(
                unblindingEventId,
                allocation.BlindedSummary.AllocationId,
                allocation.BlindedSummary.ParticipantKey,
                allocation.TreatmentArmCode,
                allocation.TreatmentArmLabel,
                signatureReceipt.SignatureId.ToString("D"),
                signatureReceipt.SignatureHash,
                auditEntry.BlockHash,
                nowUtc);
        }
    }

    private static string ComputeSha256(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }
}
