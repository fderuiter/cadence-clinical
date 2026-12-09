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
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.SupplyCustody;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Randomization;

internal sealed partial class AllocateSchemeGovernanceService
{
    public async Task<Result<RandomizationResponse>> RandomizeAsync(
        GxPCallerContext caller,
        string subjectCode,
        RandomizeSubjectRequest request,
        string changeReason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Authenticated tenant-scoped caller is required.");
        }

        if (string.IsNullOrWhiteSpace(subjectCode))
        {
            return DomainError.Validation("ALLOCATE.SUBJECT_REQUIRED", "SubjectCode is required.");
        }

        string normalizedSubject = subjectCode.Trim();
        if (!scope.CanAccessParticipant(caller, normalizedSubject))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Caller does not have access to this participant.");
        }

        string? siteCode = string.IsNullOrWhiteSpace(request.SiteCode) ? null : request.SiteCode.Trim();
        if (siteCode is not null && !scope.CanAccessSite(caller, siteCode))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Caller does not have access to the specified site.");
        }

        string? studyCode = await ResolveStudyCodeForRandomizationAsync(caller, request.StudyCode, normalizedSubject, cancellationToken).ConfigureAwait(false);
        if (studyCode is null)
        {
            return DomainError.NotFound("ALLOCATE.SCHEME_NOT_FOUND", "No approved randomization scheme is available for this caller and study.");
        }

        if (!scope.CanAccessStudy(caller, studyCode))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Caller does not have access to this study.");
        }

        if (!await writeLock.IsWritableAsync(studyCode, siteCode, normalizedSubject, cancellationToken).ConfigureAwait(false))
        {
            return DomainError.Conflict("ALLOCATE.STUDY_LOCKED", "Study, site, or participant is currently locked.");
        }

        string effectiveReason = ResolveReason(changeReason, request.ReasonForChange, "Randomize enrolled participant");

        return await db.ExecuteGxPProductWriteAsync<Result<RandomizationResponse>>(async ct =>
        {
            bool alreadyRandomized = await db.SubjectAllocations
                .AnyAsync(a => a.TenantId == caller.TenantId && a.StudyCode == studyCode && a.SubjectCode == normalizedSubject, ct)
                .ConfigureAwait(false);
            if (alreadyRandomized)
            {
                return DomainError.Conflict("ALLOCATE.ALREADY_RANDOMIZED", $"Participant '{normalizedSubject}' is already randomized in study '{studyCode}'.");
            }

            AllocateSchemeVersion? scheme = await db.SchemeVersions
                .FirstOrDefaultAsync(s => s.TenantId == caller.TenantId && s.StudyCode == studyCode && s.Status == AllocateSchemeStatus.Approved, ct)
                .ConfigureAwait(false);
            if (scheme is null)
            {
                return DomainError.NotFound("ALLOCATE.SCHEME_NOT_FOUND", $"No approved randomization scheme found for study '{studyCode}'.");
            }

            Dictionary<string, int> arms = JsonSerializer.Deserialize<Dictionary<string, int>>(scheme.ArmsJson, JsonOptions) ?? new();
            Dictionary<string, List<string>> configuredFactors = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(scheme.StratificationFactorsJson, JsonOptions) ?? new();

            Dictionary<string, object> providedFactors = (request.StratificationFactors ?? new Dictionary<string, string>())
                .ToDictionary(kv => kv.Key.Trim(), kv => (object)(kv.Value?.Trim() ?? string.Empty), StringComparer.Ordinal);

            if (!TryValidateAndBuildStratum(configuredFactors, providedFactors, out string stratumKey, out string? factorError))
            {
                return DomainError.Validation("ALLOCATE.INVALID_STRATIFICATION", factorError!);
            }

            DateTimeOffset nowOffset = clock.UtcNow;
            DateTime nowUtc = nowOffset.UtcDateTime;
            Guid allocationId = Guid.CreateVersion7();

            string assignedArm;
            int sequence;
            AllocateListSlot? consumedSlot = null;

            if (scheme.Method == AllocateSchemeMethod.PermutedBlock)
            {
                consumedSlot = await db.ListSlots
                    .Where(slot => slot.SchemeId == scheme.Id && slot.StratumKey == stratumKey && slot.AllocationId == null)
                    .OrderBy(slot => slot.Sequence)
                    .FirstOrDefaultAsync(ct)
                    .ConfigureAwait(false);

                if (consumedSlot is null)
                {
                    return DomainError.Conflict("ALLOCATE.LIST_EXHAUSTED", $"No remaining randomization slots for stratum '{stratumKey}'.");
                }

                assignedArm = protector.Reveal(consumedSlot.ArmCiphertext, SlotPurpose(scheme.Id, consumedSlot.StratumKey, consumedSlot.Sequence));
                sequence = consumedSlot.Sequence;
            }
            else
            {
                List<AllocateSubjectAllocation> prior = await db.SubjectAllocations
                    .AsNoTracking()
                    .Where(a => a.SchemeId == scheme.Id)
                    .OrderBy(a => a.Sequence)
                    .ToListAsync(ct)
                    .ConfigureAwait(false);

                List<Dictionary<string, object>> history = prior.Select(p =>
                {
                    string arm = protector.Reveal(p.ArmCiphertext, SubjectPurpose(p.StudyCode, p.SubjectCode));
                    Dictionary<string, string> f = JsonSerializer.Deserialize<Dictionary<string, string>>(p.StratificationFactorsJson, JsonOptions) ?? new();
                    return new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["assigned_arm"] = arm,
                        ["stratification_factors"] = f.ToDictionary(kv => kv.Key, kv => (object)kv.Value, StringComparer.Ordinal)
                    };
                }).ToList();

                var minConfig = new MinimizationConfig(
                    ArmsRatios: arms,
                    StratificationFactors: configuredFactors.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                    PPreferred: scheme.PreferredArmProbability);

                SubjectAllocationResult minResult = MinimizationEngine.Allocate(
                    minConfig,
                    new SubjectAllocationRequest(
                        StudyId: studyCode,
                        SubjectId: normalizedSubject,
                        SiteId: siteCode ?? string.Empty,
                        StratificationFactors: providedFactors,
                        AllSubjectFactors: history));

                assignedArm = minResult.AssignedArm;
                sequence = prior.Count + 1;
            }

            string? assignedKitNumber = null;
            if (scheme.RequiresKit)
            {
                if (string.IsNullOrWhiteSpace(siteCode))
                {
                    return DomainError.Validation("ALLOCATE.SITE_REQUIRED", "SiteCode is required when scheme requires kit dispensation.");
                }

                List<AllocateIpKitItem> candidateKits = await db.IpKitInventoryItems
                    .Where(k => k.TenantId == caller.TenantId
                        && k.StudyCode == studyCode
                        && k.SiteCode == siteCode
                        && k.Status == "AVAILABLE"
                        && k.ExpirationDate > nowOffset)
                    .OrderBy(k => k.ExpirationDate)
                    .ThenBy(k => k.KitNumber)
                    .ToListAsync(ct)
                    .ConfigureAwait(false);

                AllocateIpKitItem? kit = candidateKits.FirstOrDefault(k =>
                {
                    if (string.IsNullOrWhiteSpace(k.TreatmentArm))
                    {
                        return true;
                    }

                    string kitArmPurpose = AllocateIpKitService.BuildKitArmPurpose(caller.TenantId, studyCode, siteCode, k.KitNumber);
                    string decryptedKitArm = protector.Reveal(k.TreatmentArm, kitArmPurpose);
                    return string.Equals(decryptedKitArm, assignedArm, StringComparison.Ordinal);
                });

                if (kit is null)
                {
                    return DomainError.Conflict("ALLOCATE.NO_KIT_AVAILABLE", $"No available un-expired IP kit for arm at site '{siteCode}'.");
                }

                kit.Status = "DISPENSED";
                kit.AssignedSubjectCode = normalizedSubject;
                kit.AssignedRandomizationId = allocationId;
                kit.DispensedAt = nowOffset;
                kit.ReasonForChange = effectiveReason;
                assignedKitNumber = kit.KitNumber;
            }

            var allocation = new AllocateSubjectAllocation
            {
                Id = allocationId,
                TenantId = caller.TenantId,
                SchemeId = scheme.Id,
                SchemeVersion = scheme.Version,
                StudyCode = studyCode,
                SiteCode = siteCode,
                SubjectCode = normalizedSubject,
                StratumKey = stratumKey,
                StratificationFactorsJson = JsonSerializer.Serialize(
                    providedFactors.ToDictionary(kv => kv.Key, kv => kv.Value?.ToString() ?? string.Empty, StringComparer.Ordinal),
                    JsonOptions),
                Sequence = sequence,
                ArmCiphertext = protector.Protect(assignedArm, SubjectPurpose(studyCode, normalizedSubject)),
                KitNumber = assignedKitNumber,
                AllocatedAt = nowOffset,
                AllocatedBy = caller.ActorId,
                CreatedAt = nowUtc,
                CreatedBy = caller.ActorId,
                ReasonForChange = effectiveReason,
                VersionIndex = 1
            };

            db.SubjectAllocations.Add(allocation);

            if (consumedSlot is not null)
            {
                consumedSlot.AllocationId = allocation.Id;
                consumedSlot.ConsumedAt = nowOffset;
                consumedSlot.ReasonForChange = effectiveReason;
            }

            return Result<RandomizationResponse>.Success(new RandomizationResponse(
                RandomizationId: allocation.Id,
                SubjectCode: allocation.SubjectCode,
                StudyCode: allocation.StudyCode,
                SchemeVersion: allocation.SchemeVersion,
                StratumKey: allocation.StratumKey,
                KitNumber: allocation.KitNumber,
                Status: "RANDOMIZED",
                RandomizedAt: allocation.AllocatedAt));
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<IReadOnlyList<RandomizationResponse>>> ListBlindedAllocationsAsync(
        GxPCallerContext caller,
        string studyCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Authenticated tenant-scoped caller is required.");
        }

        if (string.IsNullOrWhiteSpace(studyCode))
        {
            return DomainError.Validation("ALLOCATE.STUDY_REQUIRED", "StudyCode is required.");
        }

        string trimmedStudy = studyCode.Trim();
        if (!scope.CanAccessStudy(caller, trimmedStudy))
        {
            return DomainError.Forbidden("ALLOCATE.OUTSIDE_SCOPE", "Caller does not have access to this study.");
        }

        // Blinded projection: never selects ArmCiphertext.
        List<RandomizationResponse> rows = await db.SubjectAllocations
            .AsNoTracking()
            .Where(a => a.TenantId == caller.TenantId && a.StudyCode == trimmedStudy)
            .OrderBy(a => a.Sequence)
            .Select(a => new RandomizationResponse(
                a.Id,
                a.SubjectCode,
                a.StudyCode,
                a.SchemeVersion,
                a.StratumKey,
                a.KitNumber,
                "RANDOMIZED",
                a.AllocatedAt))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return Result<IReadOnlyList<RandomizationResponse>>.Success(rows);
    }

    public async Task<RevealedAllocation?> RevealAsync(
        GxPCallerContext caller,
        string subjectCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(subjectCode))
        {
            return null;
        }

        string normalized = subjectCode.Trim();
        List<AllocateSubjectAllocation> matches = await db.SubjectAllocations
            .AsNoTracking()
            .Where(a => a.TenantId == caller.TenantId && a.SubjectCode == normalized)
            .OrderByDescending(a => a.AllocatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        AllocateSubjectAllocation? allocation = matches.FirstOrDefault(a => scope.CanAccessStudy(caller, a.StudyCode));
        if (allocation is null)
        {
            return null;
        }

        string arm = protector.Reveal(allocation.ArmCiphertext, SubjectPurpose(allocation.StudyCode, allocation.SubjectCode));
        return new RevealedAllocation(arm, allocation.KitNumber);
    }

    public async Task<string?> GetSchemeStudyAsync(
        GxPCallerContext caller,
        Guid schemeId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty)
        {
            return null;
        }

        return await db.SchemeVersions
            .AsNoTracking()
            .Where(s => s.TenantId == caller.TenantId && s.Id == schemeId)
            .Select(s => s.StudyCode)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<string?> ResolveStudyCodeForRandomizationAsync(
        GxPCallerContext caller,
        string? explicitStudyCode,
        string subjectCode,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitStudyCode))
        {
            return explicitStudyCode.Trim();
        }

        List<string> approvedStudies = await db.SchemeVersions
            .AsNoTracking()
            .Where(s => s.TenantId == caller.TenantId && s.Status == AllocateSchemeStatus.Approved)
            .Select(s => s.StudyCode)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<string> accessibleApproved = approvedStudies.Where(s => scope.CanAccessStudy(caller, s)).ToList();
        if (accessibleApproved.Count == 1)
        {
            return accessibleApproved[0];
        }

        string? existingStudy = await db.SubjectAllocations
            .AsNoTracking()
            .Where(a => a.TenantId == caller.TenantId && a.SubjectCode == subjectCode)
            .Select(a => a.StudyCode)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (existingStudy is not null)
        {
            return existingStudy;
        }

        return caller.AssignedStudies.Count == 1 && caller.AssignedStudies.First() != "*"
            ? caller.AssignedStudies.First()
            : accessibleApproved.FirstOrDefault();
    }

    private static string ResolveReason(string? primary, string? fallback, string defaultReason)
    {
        if (!string.IsNullOrWhiteSpace(primary))
        {
            return primary.Trim();
        }

        if (!string.IsNullOrWhiteSpace(fallback))
        {
            return fallback.Trim();
        }

        return defaultReason;
    }

    private static bool TryParseMethod(string method, out AllocateSchemeMethod parsed)
    {
        if (string.Equals(method, "permuted_block", StringComparison.OrdinalIgnoreCase)
            || string.Equals(method, nameof(AllocateSchemeMethod.PermutedBlock), StringComparison.OrdinalIgnoreCase))
        {
            parsed = AllocateSchemeMethod.PermutedBlock;
            return true;
        }

        if (string.Equals(method, "minimization", StringComparison.OrdinalIgnoreCase)
            || string.Equals(method, nameof(AllocateSchemeMethod.Minimization), StringComparison.OrdinalIgnoreCase))
        {
            parsed = AllocateSchemeMethod.Minimization;
            return true;
        }

        parsed = default;
        return false;
    }

    private static List<string> ExpandStrata(Dictionary<string, List<string>> factors)
    {
        if (factors.Count == 0)
        {
            return ["DEFAULT"];
        }

        List<string> keys = factors.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        List<string> current = [""];
        foreach (string key in keys)
        {
            var next = new List<string>();
            foreach (string prefix in current)
            {
                foreach (string val in factors[key])
                {
                    string part = $"{key}={val}";
                    next.Add(string.IsNullOrEmpty(prefix) ? part : $"{prefix}|{part}");
                }
            }
            current = next;
        }

        return current;
    }

    private static bool TryValidateAndBuildStratum(
        Dictionary<string, List<string>> configuredFactors,
        Dictionary<string, object> providedFactors,
        out string stratumKey,
        out string? error)
    {
        if (configuredFactors.Count == 0)
        {
            stratumKey = "DEFAULT";
            error = null;
            return true;
        }

        foreach ((string factor, List<string> allowed) in configuredFactors)
        {
            if (!providedFactors.TryGetValue(factor, out object? rawVal) || rawVal is null || string.IsNullOrWhiteSpace(rawVal.ToString()))
            {
                stratumKey = string.Empty;
                error = $"Missing required stratification factor '{factor}'.";
                return false;
            }

            string val = rawVal.ToString()!.Trim();
            if (!allowed.Contains(val, StringComparer.Ordinal))
            {
                stratumKey = string.Empty;
                error = $"Invalid value '{val}' for stratification factor '{factor}'.";
                return false;
            }
        }

        stratumKey = BlockRandomizationEngine.GenerateCanonicalStratumKey(
            providedFactors,
            configuredFactors.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList());
        error = null;
        return true;
    }

    private static string SlotPurpose(Guid schemeId, string stratumKey, int sequence) =>
        $"allocate:slot:{schemeId}:{stratumKey}:{sequence}";

    internal static string SubjectPurpose(string studyCode, string subjectCode) =>
        $"allocate:subject:{studyCode}:{subjectCode}";

    private static string ComputeConfigHash(
        string studyCode,
        AllocateSchemeMethod method,
        string armsJson,
        string factorsJson,
        string blockSizesJson,
        int slotsPerStratum,
        double preferredProb,
        bool requiresKit)
    {
        string canonical = $"{studyCode}|{method}|{armsJson}|{factorsJson}|{blockSizesJson}|{slotsPerStratum}|{preferredProb:R}|{requiresKit}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static RandomizationSchemeResponse MapScheme(AllocateSchemeVersion scheme, int listSize)
    {
        Dictionary<string, int> arms = JsonSerializer.Deserialize<Dictionary<string, int>>(scheme.ArmsJson, JsonOptions) ?? new();
        Dictionary<string, IReadOnlyList<string>> factors = (JsonSerializer.Deserialize<Dictionary<string, List<string>>>(scheme.StratificationFactorsJson, JsonOptions) ?? new())
            .ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value, StringComparer.Ordinal);
        List<int> blockSizes = JsonSerializer.Deserialize<List<int>>(scheme.BlockSizesJson, JsonOptions) ?? [];

        return new RandomizationSchemeResponse(
            Id: scheme.Id,
            StudyCode: scheme.StudyCode,
            Version: scheme.Version,
            Method: scheme.Method == AllocateSchemeMethod.PermutedBlock ? "permuted_block" : "minimization",
            Status: scheme.Status.ToString().ToUpperInvariant(),
            ArmCount: arms.Count,
            StratificationFactors: factors,
            BlockSizes: blockSizes,
            SlotsPerStratum: scheme.SlotsPerStratum,
            PreferredArmProbability: scheme.PreferredArmProbability,
            RequiresKit: scheme.RequiresKit,
            ListSize: listSize,
            ConfigurationHash: scheme.ConfigurationHash,
            DraftedBy: scheme.DraftedBy,
            DraftedAt: scheme.DraftedAt,
            ApprovedBy: scheme.ApprovedBy,
            ApprovedAt: scheme.ApprovedAt,
            RetiredAt: scheme.RetiredAt);
    }
}
