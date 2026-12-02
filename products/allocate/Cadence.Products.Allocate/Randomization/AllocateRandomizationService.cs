using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Allocate.Contracts;

namespace Cadence.Products.Allocate.Randomization;

/// <summary>
/// Blinded-safe randomization scheme and participant assignment service for Cadence Allocate.
/// </summary>
public sealed class AllocateRandomizationService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    AllocateStateStore store) : IAllocateRandomizationService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly AllocateStateStore _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <inheritdoc />
    public Task<RandomizationSchemeSummary> RegisterSchemeAsync(
        GxPCallerContext caller,
        RandomizationSchemeRegistration request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SchemeCode);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.BlockSize, 0);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        if (request.Arms is null || request.Arms.Count == 0)
        {
            throw new ArgumentException("At least one treatment arm must be defined.", nameof(request));
        }

        var normalizedArms = new List<TreatmentArmDefinition>(request.Arms.Count);
        foreach (TreatmentArmDefinition arm in request.Arms)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(arm.ArmCode);
            ArgumentException.ThrowIfNullOrWhiteSpace(arm.ArmLabel);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(arm.AllocationRatio, 0);
            normalizedArms.Add(new TreatmentArmDefinition(arm.ArmCode.Trim(), arm.ArmLabel.Trim(), arm.AllocationRatio));
        }

        string scopeKey = AllocateStateStore.StudyScopeKey(request.TenantKey, request.StudyKey);
        lock (_store.GetGate(scopeKey))
        {
            Guid schemeId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;
            string schemeCode = request.SchemeCode.Trim();

            string payloadJson = JsonSerializer.Serialize(new
            {
                scheme_id = schemeId,
                study_key = request.StudyKey.Value,
                scheme_code = schemeCode,
                block_size = request.BlockSize,
                arm_count = normalizedArms.Count,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "REGISTER_SCHEME",
                "AllocateRandomizationScheme",
                schemeId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            var summary = new RandomizationSchemeSummary(
                schemeId,
                request.TenantKey,
                request.StudyKey,
                schemeCode,
                request.BlockSize,
                normalizedArms.Count,
                auditEntry.BlockHash,
                nowUtc);

            _store.AddScheme(scopeKey, new AllocateStateStore.StoredScheme(summary, normalizedArms));
            return Task.FromResult(summary);
        }
    }

    /// <inheritdoc />
    public Task<RandomizationReceipt> AssignParticipantAsync(
        GxPCallerContext caller,
        RandomizationAssignmentRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);

        if (request.SchemeId == Guid.Empty)
        {
            throw new ArgumentException("SchemeId must be non-empty.", nameof(request));
        }

        if (request.ParticipantKey.IsEmpty)
        {
            throw new ArgumentException("ParticipantKey must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.StratumKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.KitReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string scopeKey = AllocateStateStore.StudyScopeKey(request.TenantKey, request.StudyKey);
        lock (_store.GetGate(scopeKey))
        {
            AllocateStateStore.StoredScheme scheme = _store.FindScheme(scopeKey, request.SchemeId)
                ?? throw new KeyNotFoundException($"Randomization scheme '{request.SchemeId:D}' was not found.");

            if (_store.HasParticipantAllocation(scopeKey, request.ParticipantKey))
            {
                throw new InvalidOperationException($"Participant '{request.ParticipantKey}' is already randomized in this study.");
            }

            int sequenceNumber = _store.NextSequenceNumber(scopeKey, request.SchemeId);
            TreatmentArmDefinition selectedArm = SelectArmByRatio(scheme.Arms, sequenceNumber);

            Guid allocationId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;
            string stratumKey = request.StratumKey.Trim();
            string kitReference = request.KitReference.Trim();

            // Blinded audit payload: never includes treatment arm code or label.
            string blindedPayloadJson = JsonSerializer.Serialize(new
            {
                allocation_id = allocationId,
                study_key = request.StudyKey.Value,
                scheme_id = request.SchemeId,
                participant_key = request.ParticipantKey.Value,
                stratum_key = stratumKey,
                kit_reference = kitReference,
                sequence_number = sequenceNumber,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "RANDOMIZE_PARTICIPANT",
                "AllocateRandomizationAllocation",
                allocationId.ToString("D"),
                request.ReasonForChange.Trim(),
                blindedPayloadJson,
                nowUtc));

            var blindedSummary = new BlindedAllocationSummary(
                allocationId,
                request.TenantKey,
                request.StudyKey,
                request.ParticipantKey,
                kitReference,
                stratumKey,
                sequenceNumber,
                auditEntry.BlockHash,
                nowUtc);

            _store.AddAllocation(
                scopeKey,
                new AllocateStateStore.StoredAllocation(blindedSummary, selectedArm.ArmCode, selectedArm.ArmLabel));

            var receipt = new RandomizationReceipt(
                allocationId,
                kitReference,
                stratumKey,
                sequenceNumber,
                auditEntry.BlockHash,
                nowUtc);

            return Task.FromResult(receipt);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<BlindedAllocationSummary>> ListBlindedAllocationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<BlindedAllocationSummary>>([]);
        }

        string scopeKey = AllocateStateStore.StudyScopeKey(tenantKey, studyKey);
        lock (_store.GetGate(scopeKey))
        {
            return Task.FromResult(_store.GetBlindedAllocations(scopeKey));
        }
    }

    private static TreatmentArmDefinition SelectArmByRatio(IReadOnlyList<TreatmentArmDefinition> arms, int sequenceNumber)
    {
        int totalWeight = arms.Sum(static a => a.AllocationRatio);
        int slot = (sequenceNumber - 1) % totalWeight;
        int cursor = 0;
        foreach (TreatmentArmDefinition arm in arms)
        {
            cursor += arm.AllocationRatio;
            if (slot < cursor)
            {
                return arm;
            }
        }

        return arms[^1];
    }

    internal static void ValidateCallerAndScope(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey)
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
}
