using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Allocate.Contracts;

namespace Cadence.Products.Allocate.Randomization;

/// <summary>
/// Thread-safe in-process state store shared by Allocate randomization, unblinding, and supply custody services.
/// </summary>
public sealed class AllocateStateStore
{
    public sealed record StoredScheme(
        RandomizationSchemeSummary Summary,
        IReadOnlyList<TreatmentArmDefinition> Arms);

    public sealed record StoredAllocation(
        BlindedAllocationSummary BlindedSummary,
        string TreatmentArmCode,
        string TreatmentArmLabel);

    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<StoredScheme>> _schemes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<StoredAllocation>> _allocations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<SupplyKitCustodySummary>> _kits = new(StringComparer.Ordinal);

    public static string StudyScopeKey(ClinicalTenantId tenantKey, ClinicalStudyId studyKey) =>
        $"{tenantKey.Value:D}|{studyKey.Value:D}";

    public object GetGate(string scopeKey) => _gates.GetOrAdd(scopeKey, static _ => new object());

    public void AddScheme(string scopeKey, StoredScheme scheme)
    {
        List<StoredScheme> list = _schemes.GetOrAdd(scopeKey, static _ => []);
        if (list.Any(s => string.Equals(s.Summary.SchemeCode, scheme.Summary.SchemeCode, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Randomization scheme '{scheme.Summary.SchemeCode}' already exists for this study.");
        }

        list.Add(scheme);
    }

    public StoredScheme? FindScheme(string scopeKey, Guid schemeId) =>
        _schemes.TryGetValue(scopeKey, out List<StoredScheme>? list)
            ? list.FirstOrDefault(s => s.Summary.SchemeId == schemeId)
            : null;

    public int NextSequenceNumber(string scopeKey, Guid schemeId) =>
        _allocations.TryGetValue(scopeKey, out List<StoredAllocation>? list)
            ? list.Count + 1
            : 1;

    public bool HasParticipantAllocation(string scopeKey, ClinicalParticipantId participantKey) =>
        _allocations.TryGetValue(scopeKey, out List<StoredAllocation>? list)
        && list.Any(a => a.BlindedSummary.ParticipantKey == participantKey);

    public void AddAllocation(string scopeKey, StoredAllocation allocation)
    {
        List<StoredAllocation> list = _allocations.GetOrAdd(scopeKey, static _ => []);
        list.Add(allocation);
    }

    public StoredAllocation? FindAllocation(string scopeKey, Guid allocationId) =>
        _allocations.TryGetValue(scopeKey, out List<StoredAllocation>? list)
            ? list.FirstOrDefault(a => a.BlindedSummary.AllocationId == allocationId)
            : null;

    public IReadOnlyList<BlindedAllocationSummary> GetBlindedAllocations(string scopeKey) =>
        _allocations.TryGetValue(scopeKey, out List<StoredAllocation>? list)
            ? list.Select(static a => a.BlindedSummary).ToArray()
            : [];

    public void AddKit(string scopeKey, SupplyKitCustodySummary kit)
    {
        List<SupplyKitCustodySummary> list = _kits.GetOrAdd(scopeKey, static _ => []);
        if (list.Any(k => string.Equals(k.KitReference, kit.KitReference, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Supply kit '{kit.KitReference}' is already registered for this study.");
        }

        list.Add(kit);
    }

    public SupplyKitCustodySummary UpdateKit(
        string scopeKey,
        Guid kitId,
        Func<SupplyKitCustodySummary, SupplyKitCustodySummary> updater)
    {
        if (!_kits.TryGetValue(scopeKey, out List<SupplyKitCustodySummary>? list))
        {
            throw new KeyNotFoundException($"Supply kit '{kitId:D}' was not found.");
        }

        int index = list.FindIndex(k => k.KitId == kitId);
        if (index < 0)
        {
            throw new KeyNotFoundException($"Supply kit '{kitId:D}' was not found.");
        }

        SupplyKitCustodySummary updated = updater(list[index]);
        list[index] = updated;
        return updated;
    }

    public IReadOnlyList<SupplyKitCustodySummary> GetKits(string scopeKey) =>
        _kits.TryGetValue(scopeKey, out List<SupplyKitCustodySummary>? list)
            ? [.. list]
            : [];
}
