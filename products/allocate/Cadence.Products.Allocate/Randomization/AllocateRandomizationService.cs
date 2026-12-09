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
using Cadence.Core.GxP.Time;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Randomization;

/// <summary>
/// Blinded-safe randomization scheme and participant assignment service for Cadence Allocate
/// persisted in schema <c>allocate</c> with AES-256-GCM encrypted arm assignments at rest.
/// </summary>
public sealed class AllocateRandomizationService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    AllocateDbContext db,
    IAllocationProtector protector) : IAllocateRandomizationService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly AllocateDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IAllocationProtector _protector = protector ?? throw new ArgumentNullException(nameof(protector));

    internal sealed record ProtectedArmPayload(string ArmCode, string ArmLabel);

    internal static string BuildArmProtectionPurpose(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey) =>
        $"allocate.arm.v1:{tenantKey.Value:D}:{studyKey.Value:D}:{participantKey.Value:D}";

    /// <inheritdoc />
    public async Task<RandomizationSchemeSummary> RegisterSchemeAsync(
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
        var seenArmCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TreatmentArmDefinition arm in request.Arms)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(arm.ArmCode);
            ArgumentException.ThrowIfNullOrWhiteSpace(arm.ArmLabel);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(arm.AllocationRatio, 0);
            string trimmedCode = arm.ArmCode.Trim();
            if (!seenArmCodes.Add(trimmedCode))
            {
                throw new ArgumentException($"Duplicate treatment arm code '{trimmedCode}'.", nameof(request));
            }

            normalizedArms.Add(new TreatmentArmDefinition(trimmedCode, arm.ArmLabel.Trim(), arm.AllocationRatio));
        }

        string schemeCode = request.SchemeCode.Trim();
        string reasonForChange = request.ReasonForChange.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            bool exists = await _db.RandomizationSchemes
                .AsNoTracking()
                .AnyAsync(
                    s => s.TenantId == request.TenantKey
                        && s.StudyKey == request.StudyKey
                        && s.SchemeCode == schemeCode,
                    ct)
                .ConfigureAwait(false);
            if (exists)
            {
                throw new InvalidOperationException($"Randomization scheme '{schemeCode}' already exists for this study.");
            }

            Guid schemeId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;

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
                reasonForChange,
                payloadJson,
                nowUtc));

            var schemeEntity = new AllocateRandomizationScheme
            {
                Id = schemeId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                SchemeCode = schemeCode,
                BlockSize = request.BlockSize,
                AuditBlockHash = auditEntry.BlockHash,
                RegisteredAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = reasonForChange,
                VersionIndex = 1,
            };

            _db.RandomizationSchemes.Add(schemeEntity);

            foreach (TreatmentArmDefinition arm in normalizedArms)
            {
                _db.TreatmentArms.Add(new AllocateTreatmentArm
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = request.TenantKey,
                    StudyKey = request.StudyKey,
                    SchemeId = schemeId,
                    ArmCode = arm.ArmCode,
                    ArmLabel = arm.ArmLabel,
                    AllocationRatio = arm.AllocationRatio,
                    CreatedAt = nowUtc.UtcDateTime,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = reasonForChange,
                    VersionIndex = 1,
                });
            }

            return new RandomizationSchemeSummary(
                schemeId,
                request.TenantKey,
                request.StudyKey,
                schemeCode,
                request.BlockSize,
                normalizedArms.Count,
                auditEntry.BlockHash,
                nowUtc);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RandomizationReceipt> AssignParticipantAsync(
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

        string stratumKey = request.StratumKey.Trim();
        string kitReference = request.KitReference.Trim();
        string reasonForChange = request.ReasonForChange.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            bool schemeExists = await _db.RandomizationSchemes
                .AsNoTracking()
                .AnyAsync(
                    s => s.TenantId == request.TenantKey
                        && s.StudyKey == request.StudyKey
                        && s.Id == request.SchemeId,
                    ct)
                .ConfigureAwait(false);
            if (!schemeExists)
            {
                throw new KeyNotFoundException($"Randomization scheme '{request.SchemeId:D}' was not found.");
            }

            bool duplicateParticipant = await _db.RandomizationAllocations
                .AsNoTracking()
                .AnyAsync(
                    a => a.TenantId == request.TenantKey
                        && a.StudyKey == request.StudyKey
                        && a.ParticipantKey == request.ParticipantKey,
                    ct)
                .ConfigureAwait(false);
            if (duplicateParticipant)
            {
                throw new InvalidOperationException($"Participant '{request.ParticipantKey}' is already randomized in this study.");
            }

            List<AllocateTreatmentArm> arms = await _db.TreatmentArms
                .AsNoTracking()
                .Where(a => a.TenantId == request.TenantKey && a.StudyKey == request.StudyKey && a.SchemeId == request.SchemeId)
                .OrderBy(a => a.Id)
                .ToListAsync(ct)
                .ConfigureAwait(false);
            if (arms.Count == 0)
            {
                throw new InvalidOperationException($"Randomization scheme '{request.SchemeId:D}' has no treatment arms configured.");
            }

            int sequenceNumber = (await _db.RandomizationAllocations
                .AsNoTracking()
                .Where(a => a.TenantId == request.TenantKey && a.SchemeId == request.SchemeId)
                .Select(a => (int?)a.SequenceNumber)
                .MaxAsync(ct)
                .ConfigureAwait(false) ?? 0) + 1;

            AllocateTreatmentArm selectedArm = SelectArmByRatio(arms, sequenceNumber);

            Guid allocationId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;

            string armPayloadJson = JsonSerializer.Serialize(new ProtectedArmPayload(selectedArm.ArmCode, selectedArm.ArmLabel));
            string armCiphertext = _protector.Protect(
                armPayloadJson,
                BuildArmProtectionPurpose(request.TenantKey, request.StudyKey, request.ParticipantKey));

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
                reasonForChange,
                blindedPayloadJson,
                nowUtc));

            _db.RandomizationAllocations.Add(new AllocateRandomizationAllocation
            {
                Id = allocationId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                SchemeId = request.SchemeId,
                TreatmentArmId = selectedArm.Id,
                ArmCiphertext = armCiphertext,
                ParticipantKey = request.ParticipantKey,
                StratumKey = stratumKey,
                KitReference = kitReference,
                SequenceNumber = sequenceNumber,
                AuditBlockHash = auditEntry.BlockHash,
                AllocatedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = reasonForChange,
                VersionIndex = 1,
            });

            return new RandomizationReceipt(
                allocationId,
                kitReference,
                stratumKey,
                sequenceNumber,
                auditEntry.BlockHash,
                nowUtc);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<BlindedAllocationSummary>> ListBlindedAllocationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        // Blinded projection: never selects ArmCiphertext or joins TreatmentArm.
        return await _db.RandomizationAllocations
            .AsNoTracking()
            .Where(a => a.TenantId == tenantKey && a.StudyKey == studyKey)
            .OrderBy(a => a.SequenceNumber)
            .Select(a => new BlindedAllocationSummary(
                a.Id,
                a.TenantId,
                a.StudyKey,
                a.ParticipantKey,
                a.KitReference,
                a.StratumKey,
                a.SequenceNumber,
                a.AuditBlockHash,
                a.AllocatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static AllocateTreatmentArm SelectArmByRatio(IReadOnlyList<AllocateTreatmentArm> arms, int sequenceNumber)
    {
        int totalWeight = arms.Sum(static a => a.AllocationRatio);
        int slot = (sequenceNumber - 1) % totalWeight;
        int cursor = 0;
        foreach (AllocateTreatmentArm arm in arms)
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
