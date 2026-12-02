using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Assure.Contracts;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Exception raised when a write operation targets a locked study (<c>LOCK_ACTIVE</c>).
/// </summary>
public sealed class StudyLockActiveException(ClinicalStudyId studyKey, string message)
    : InvalidOperationException(message)
{
    public const string LockActiveCode = "LOCK_ACTIVE";

    public string ErrorCode { get; } = LockActiveCode;

    public ClinicalStudyId StudyKey { get; } = studyKey;
}

/// <summary>
/// Thread-safe in-memory state store for Cadence Assure CtQ factors, CAPA records,
/// lock-readiness snapshots, and active study database locks.
/// </summary>
internal sealed class AssureQualityStore
{
    internal sealed record StudyLockRecord(string SignatureReceiptId, DateTimeOffset LockedAtUtc);

    private readonly ConcurrentDictionary<string, List<CtqFactorSummary>> _ctqFactors = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<AssureCapaSummary>> _capas = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LockReadinessSnapshot> _latestReadiness = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, StudyLockRecord> _locksByStudy = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.Ordinal);

    internal static string StudyKey(ClinicalTenantId tenantKey, ClinicalStudyId studyKey) =>
        $"{tenantKey.Value:D}|{studyKey.Value:D}";

    internal object GetGate(string key) => _gates.GetOrAdd(key, static _ => new object());

    internal void ThrowIfLocked(string key, ClinicalStudyId studyKey)
    {
        if (_locksByStudy.ContainsKey(key))
        {
            throw new StudyLockActiveException(
                studyKey,
                $"Write refused ({StudyLockActiveException.LockActiveCode}): study '{studyKey}' is locked.");
        }
    }

    internal bool TryGetLock(string key, out StudyLockRecord? record) =>
        _locksByStudy.TryGetValue(key, out record);

    internal void SetLock(string key, StudyLockRecord record) =>
        _locksByStudy[key] = record;

    internal bool IsLocked(string key) => _locksByStudy.ContainsKey(key);

    internal void AddCtqFactor(string key, CtqFactorSummary factor) =>
        _ctqFactors.GetOrAdd(key, static _ => []).Add(factor);

    internal IReadOnlyList<CtqFactorSummary> GetCtqFactors(string key) =>
        _ctqFactors.TryGetValue(key, out List<CtqFactorSummary>? list) ? list.ToArray() : [];

    internal bool HasCtqFactor(string key, Guid ctqFactorId) =>
        _ctqFactors.TryGetValue(key, out List<CtqFactorSummary>? list)
        && list.Any(f => f.FactorId == ctqFactorId);

    internal void AddCapa(string key, AssureCapaSummary capa) =>
        _capas.GetOrAdd(key, static _ => []).Add(capa);

    internal IReadOnlyList<AssureCapaSummary> GetCapas(string key) =>
        _capas.TryGetValue(key, out List<AssureCapaSummary>? list) ? list.ToArray() : [];

    internal int CountOpenCapas(string key) =>
        _capas.TryGetValue(key, out List<AssureCapaSummary>? list)
            ? list.Count(static c => !string.Equals(c.Status, "Closed", StringComparison.OrdinalIgnoreCase))
            : 0;

    internal AssureCapaSummary UpdateCapa(string key, Guid capaId, Func<AssureCapaSummary, AssureCapaSummary> updater)
    {
        if (!_capas.TryGetValue(key, out List<AssureCapaSummary>? list))
        {
            throw new KeyNotFoundException($"CAPA '{capaId:D}' was not found.");
        }

        int index = list.FindIndex(c => c.CapaId == capaId);
        if (index < 0)
        {
            throw new KeyNotFoundException($"CAPA '{capaId:D}' was not found.");
        }

        AssureCapaSummary updated = updater(list[index]);
        list[index] = updated;
        return updated;
    }

    internal void SetLatestReadiness(string key, LockReadinessSnapshot snapshot) =>
        _latestReadiness[key] = snapshot;

    internal bool TryGetLatestReadiness(string key, out LockReadinessSnapshot? snapshot) =>
        _latestReadiness.TryGetValue(key, out snapshot);
}
