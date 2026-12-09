using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Randomization;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Randomization;

/// <summary>
/// Versioned study randomization scheme governance and blinded participant allocation persisted in schema <c>allocate</c>.
/// </summary>
internal sealed partial class AllocateSchemeGovernanceService(
    AllocateDbContext db,
    IAllocationProtector protector,
    IGxPScopeGuard scope,
    IGxPClock clock,
    IGxPClinicalWriteLock writeLock) : IAllocateSchemeGovernanceService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<Result<RandomizationSchemeResponse>> DraftSchemeAsync(
        GxPCallerContext caller,
        RandomizationSchemeDraftRequest request,
        string? reasonForChange,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Authenticated tenant-scoped caller is required.");
        }

        if (string.IsNullOrWhiteSpace(request.StudyCode))
        {
            return DomainError.Validation("ALLOCATE.STUDY_REQUIRED", "StudyCode is required.");
        }

        string studyCode = request.StudyCode.Trim();
        if (!scope.CanAccessStudy(caller, studyCode))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Caller does not have access to this study.");
        }

        if (!await writeLock.IsWritableAsync(studyCode, null, null, cancellationToken).ConfigureAwait(false))
        {
            return DomainError.Conflict("ALLOCATE.STUDY_LOCKED", "Study is currently locked and cannot draft randomization schemes.");
        }

        if (!TryParseMethod(request.Method, out AllocateSchemeMethod method))
        {
            return DomainError.Validation("ALLOCATE.INVALID_METHOD", $"Unsupported randomization method '{request.Method}'.");
        }

        if (request.Arms is null || request.Arms.Count < 2 || request.Arms.Any(kv => string.IsNullOrWhiteSpace(kv.Key) || kv.Value <= 0))
        {
            return DomainError.Validation("ALLOCATE.INVALID_ARMS", "At least two treatment arms with positive integer ratios are required.");
        }

        Dictionary<string, int> arms = request.Arms
            .OrderBy(kv => kv.Key.Trim(), StringComparer.Ordinal)
            .ToDictionary(kv => kv.Key.Trim(), kv => kv.Value, StringComparer.Ordinal);
        int ratioSum = arms.Values.Sum();

        Dictionary<string, List<string>> factors = (request.StratificationFactors ?? new Dictionary<string, List<string>>())
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && kv.Value is { Count: > 0 })
            .OrderBy(kv => kv.Key.Trim(), StringComparer.Ordinal)
            .ToDictionary(
                kv => kv.Key.Trim(),
                kv => kv.Value.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);

        List<int> blockSizes = request.BlockSizes is { Count: > 0 }
            ? request.BlockSizes.ToList()
            : [ratioSum];
        if (method == AllocateSchemeMethod.PermutedBlock &&
            blockSizes.Any(b => b <= 0 || b % ratioSum != 0))
        {
            return DomainError.Validation("ALLOCATE.INVALID_BLOCK_SIZE", $"Block sizes must be positive multiples of arm ratio sum ({ratioSum}).");
        }

        int defaultSlots = method == AllocateSchemeMethod.PermutedBlock ? Math.Max(blockSizes.Max() * 4, ratioSum * 4) : 0;
        int slotsPerStratum = request.SlotsPerStratum ?? defaultSlots;
        if (method == AllocateSchemeMethod.PermutedBlock && slotsPerStratum <= 0)
        {
            return DomainError.Validation("ALLOCATE.INVALID_SLOTS_PER_STRATUM", "SlotsPerStratum must be positive for permuted-block schemes.");
        }

        double preferredProb = request.PreferredArmProbability ?? 0.8;
        if (preferredProb is <= 0.0 or > 1.0)
        {
            return DomainError.Validation("ALLOCATE.INVALID_PROBABILITY", "PreferredArmProbability must be within (0, 1].");
        }

        if (method == AllocateSchemeMethod.Minimization && (factors.Count == 0 || preferredProb <= 0.5))
        {
            return DomainError.Validation("ALLOCATE.INVALID_MINIMIZATION", "Minimization requires at least one stratification factor and PreferredArmProbability > 0.5.");
        }

        string reason = ResolveReason(reasonForChange, request.ReasonForChange, "Draft randomization scheme version");
        DateTimeOffset nowOffset = clock.UtcNow;
        DateTime nowUtc = nowOffset.UtcDateTime;

        string armsJson = JsonSerializer.Serialize(arms, JsonOptions);
        string factorsJson = JsonSerializer.Serialize(factors, JsonOptions);
        string blockSizesJson = JsonSerializer.Serialize(blockSizes, JsonOptions);
        string configHash = ComputeConfigHash(studyCode, method, armsJson, factorsJson, blockSizesJson, slotsPerStratum, preferredProb, request.RequiresKit);

        (AllocateSchemeVersion createdScheme, int generatedSlotCount) = await db.ExecuteGxPProductWriteAsync(async ct =>
        {
            int nextVersion = (await db.SchemeVersions
                .Where(s => s.TenantId == caller.TenantId && s.StudyCode == studyCode)
                .Select(s => (int?)s.Version)
                .MaxAsync(ct)
                .ConfigureAwait(false) ?? 0) + 1;

            var scheme = new AllocateSchemeVersion
            {
                Id = Guid.CreateVersion7(),
                TenantId = caller.TenantId,
                StudyCode = studyCode,
                Version = nextVersion,
                Method = method,
                Status = AllocateSchemeStatus.Draft,
                ArmsJson = armsJson,
                StratificationFactorsJson = factorsJson,
                BlockSizesJson = blockSizesJson,
                SlotsPerStratum = slotsPerStratum,
                PreferredArmProbability = preferredProb,
                RequiresKit = request.RequiresKit,
                ConfigurationHash = configHash,
                DraftedBy = caller.ActorId,
                DraftedAt = nowOffset,
                CreatedAt = nowUtc,
                CreatedBy = caller.ActorId,
                ReasonForChange = reason,
                VersionIndex = 1
            };

            db.SchemeVersions.Add(scheme);
            int slotCount = 0;

            if (method == AllocateSchemeMethod.PermutedBlock)
            {
                List<string> strata = ExpandStrata(factors);
                var rawSlots = new List<(string Stratum, int Sequence, string Arm)>();
                foreach (string stratum in strata)
                {
                    int seq = 0;
                    while (seq < slotsPerStratum)
                    {
                        int chosenBlock = blockSizes[RandomNumberGenerator.GetInt32(blockSizes.Count)];
                        List<string> block = BlockRandomizationEngine.GeneratePermutedBlock(arms, chosenBlock, RandomNumberGenerator.GetInt32);
                        foreach (string arm in block)
                        {
                            seq++;
                            rawSlots.Add((stratum, seq, arm));
                        }
                    }
                }

                IReadOnlyList<string> protectedArms = protector.ProtectBatch(
                    rawSlots.Select(s => (s.Arm, SlotPurpose(scheme.Id, s.Stratum, s.Sequence))).ToList());

                for (int i = 0; i < rawSlots.Count; i++)
                {
                    db.ListSlots.Add(new AllocateListSlot
                    {
                        Id = Guid.CreateVersion7(),
                        TenantId = caller.TenantId,
                        SchemeId = scheme.Id,
                        StratumKey = rawSlots[i].Stratum,
                        Sequence = rawSlots[i].Sequence,
                        ArmCiphertext = protectedArms[i],
                        CreatedAt = nowUtc,
                        CreatedBy = caller.ActorId,
                        ReasonForChange = reason,
                        VersionIndex = 1
                    });
                }

                slotCount = rawSlots.Count;
            }

            return (scheme, slotCount);
        }, cancellationToken).ConfigureAwait(false);

        return Result<RandomizationSchemeResponse>.Success(MapScheme(createdScheme, generatedSlotCount, includeArmRatios: IsUnblindedStatistician(caller)));
    }

    public async Task<Result<RandomizationSchemeResponse>> ApproveSchemeAsync(
        GxPCallerContext caller,
        Guid schemeId,
        string changeReason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Authenticated tenant-scoped caller is required.");
        }

        if (string.IsNullOrWhiteSpace(changeReason))
        {
            return DomainError.Validation("ALLOCATE.REASON_REQUIRED", "A non-empty reason_for_change is required for scheme approval.");
        }

        AllocateSchemeVersion? scheme = await db.SchemeVersions
            .FirstOrDefaultAsync(s => s.TenantId == caller.TenantId && s.Id == schemeId, cancellationToken)
            .ConfigureAwait(false);

        if (scheme is null)
        {
            return DomainError.NotFound("ALLOCATE.SCHEME_NOT_FOUND", $"Randomization scheme '{schemeId}' was not found.");
        }

        if (!scope.CanAccessStudy(caller, scheme.StudyCode))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Caller does not have access to this scheme's study.");
        }

        if (!await writeLock.IsWritableAsync(scheme.StudyCode, null, null, cancellationToken).ConfigureAwait(false))
        {
            return DomainError.Conflict("ALLOCATE.STUDY_LOCKED", "Study is currently locked.");
        }

        if (scheme.Status != AllocateSchemeStatus.Draft)
        {
            return DomainError.Conflict("ALLOCATE.SCHEME_STATE_INVALID", $"Only Draft schemes can be approved; current status is {scheme.Status}.");
        }

        if (string.Equals(scheme.DraftedBy, caller.ActorId, StringComparison.OrdinalIgnoreCase))
        {
            return DomainError.Forbidden("ALLOCATE.SEPARATION_OF_DUTIES", "The user who drafted a randomization scheme cannot approve it.");
        }

        DateTimeOffset nowOffset = clock.UtcNow;
        string reason = changeReason.Trim();

        await db.ExecuteGxPProductWriteAsync(async ct =>
        {
            List<AllocateSchemeVersion> existingApproved = await db.SchemeVersions
                .Where(s => s.TenantId == caller.TenantId && s.StudyCode == scheme.StudyCode && s.Status == AllocateSchemeStatus.Approved && s.Id != scheme.Id)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (AllocateSchemeVersion prior in existingApproved)
            {
                prior.Status = AllocateSchemeStatus.Retired;
                prior.RetiredAt = nowOffset;
                prior.ReasonForChange = $"Superseded by scheme v{scheme.Version}: {reason}";
            }

            scheme.Status = AllocateSchemeStatus.Approved;
            scheme.ApprovedBy = caller.ActorId;
            scheme.ApprovedAt = nowOffset;
            scheme.ApprovalReason = reason;
            scheme.ReasonForChange = reason;
            return true;
        }, cancellationToken).ConfigureAwait(false);

        int slotCount = await db.ListSlots.CountAsync(s => s.SchemeId == scheme.Id, cancellationToken).ConfigureAwait(false);
        return Result<RandomizationSchemeResponse>.Success(MapScheme(scheme, slotCount, includeArmRatios: IsUnblindedStatistician(caller)));
    }

    public async Task<Result<IReadOnlyList<RandomizationSchemeResponse>>> ListSchemesAsync(
        GxPCallerContext caller,
        string? studyCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty)
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Authenticated tenant-scoped caller is required.");
        }

        if (!string.IsNullOrWhiteSpace(studyCode) && !scope.CanAccessStudy(caller, studyCode.Trim()))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Caller does not have access to the requested study.");
        }

        IQueryable<AllocateSchemeVersion> query = db.SchemeVersions.AsNoTracking()
            .Where(s => s.TenantId == caller.TenantId);

        if (!string.IsNullOrWhiteSpace(studyCode))
        {
            string normalized = studyCode.Trim();
            query = query.Where(s => s.StudyCode == normalized);
        }

        List<AllocateSchemeVersion> schemes = await query
            .OrderBy(s => s.StudyCode)
            .ThenByDescending(s => s.Version)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<AllocateSchemeVersion> visible = schemes.Where(s => scope.CanAccessStudy(caller, s.StudyCode)).ToList();
        List<Guid> ids = visible.Select(s => s.Id).ToList();

        Dictionary<Guid, int> slotCounts = ids.Count == 0
            ? new Dictionary<Guid, int>()
            : await db.ListSlots.AsNoTracking()
                .Where(slot => ids.Contains(slot.SchemeId))
                .GroupBy(slot => slot.SchemeId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken)
                .ConfigureAwait(false);

        bool includeArmRatios = IsUnblindedStatistician(caller);
        return Result<IReadOnlyList<RandomizationSchemeResponse>>.Success(
            visible.Select(s => MapScheme(s, slotCounts.GetValueOrDefault(s.Id, 0), includeArmRatios)).ToList());
    }

    private static bool IsUnblindedStatistician(GxPCallerContext caller) =>
        caller.Roles.Any(static r => string.Equals(r.Trim(), "unblinded_statistician", StringComparison.OrdinalIgnoreCase));
}
