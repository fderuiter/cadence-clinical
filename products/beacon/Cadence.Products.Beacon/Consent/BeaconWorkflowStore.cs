using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;

namespace Cadence.Products.Beacon.Consent;

/// <summary>
/// Thread-safe in-process workflow store backing Beacon vertical slices and tests.
/// </summary>
public sealed class BeaconWorkflowStore
{
    private readonly ConcurrentDictionary<string, ConsentTemplateSummary> _templates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> _comprehensionAnswerKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, List<BeaconConsentRecord>> _consentRecords = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<BeaconReconsentRequirement>> _reconsentRequirements = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, BeaconOfflineSubmissionReceipt> _offlineReceipts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ClinicalSiteId> _enrolledSites = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _ineligibleParticipants = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _locks = new(StringComparer.Ordinal);

    public void PinTemplate(ClinicalTenantId tenantKey, ClinicalStudyId studyKey, ConsentTemplateSummary template)
    {
        string key = TemplateKey(tenantKey, studyKey, template.TemplateCode, template.ConsentRevision, template.Locale);
        _templates[key] = template with { ComprehensionAnswerKey = null };
        if (template.ComprehensionAnswerKey is { Count: > 0 })
        {
            var normalizedKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> pair in template.ComprehensionAnswerKey)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                {
                    normalizedKey[pair.Key.Trim()] = pair.Value.Trim();
                }
            }

            if (normalizedKey.Count > 0)
            {
                _comprehensionAnswerKeys[key] = normalizedKey;
            }
            else
            {
                _comprehensionAnswerKeys.TryRemove(key, out _);
            }
        }
        else
        {
            _comprehensionAnswerKeys.TryRemove(key, out _);
        }
    }

    public IReadOnlyDictionary<string, string>? FindComprehensionAnswerKey(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string templateCode,
        string consentRevision,
        string locale)
    {
        string key = TemplateKey(tenantKey, studyKey, templateCode, consentRevision, locale);
        return _comprehensionAnswerKeys.TryGetValue(key, out IReadOnlyDictionary<string, string>? answerKey)
            ? answerKey
            : null;
    }

    public ConsentTemplateSummary? FindTemplate(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string templateCode,
        string consentRevision,
        string locale)
    {
        string key = TemplateKey(tenantKey, studyKey, templateCode, consentRevision, locale);
        return _templates.TryGetValue(key, out ConsentTemplateSummary? summary) ? summary : null;
    }

    public IReadOnlyList<ConsentTemplateSummary> ListTemplates(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string? locale)
    {
        string prefix = $"{tenantKey.Value:D}|{studyKey.Value:D}|";
        return [.. _templates
            .Where(kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Value)
            .Where(t => string.IsNullOrWhiteSpace(locale) || string.Equals(t.Locale, locale.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.TemplateCode, StringComparer.Ordinal)
            .ThenBy(t => t.ConsentRevision, StringComparer.Ordinal)
            .ThenBy(t => t.Locale, StringComparer.Ordinal)];
    }

    public void AddConsentRecord(BeaconConsentRecord record)
    {
        string pKey = ParticipantScopeKey(record.TenantId, record.StudyKey, record.ParticipantKey);
        object gate = _locks.GetOrAdd(pKey, static _ => new object());
        lock (gate)
        {
            List<BeaconConsentRecord> list = _consentRecords.GetOrAdd(pKey, static _ => []);
            list.Add(record);

            if (_reconsentRequirements.TryGetValue(pKey, out List<BeaconReconsentRequirement>? reqs))
            {
                foreach (BeaconReconsentRequirement req in reqs)
                {
                    if (!req.IsSatisfied
                        && string.Equals(req.TemplateCode, record.TemplateCode, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(req.RequiredRevision, record.ConsentRevision, StringComparison.OrdinalIgnoreCase))
                    {
                        req.IsSatisfied = true;
                        req.SatisfiedAtUtc = record.SignedAtUtc;
                        req.VersionIndex++;
                    }
                }
            }
        }
    }

    public IReadOnlyList<BeaconConsentRecord> GetConsentRecords(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey)
    {
        string pKey = ParticipantScopeKey(tenantKey, studyKey, participantKey);
        object gate = _locks.GetOrAdd(pKey, static _ => new object());
        lock (gate)
        {
            return _consentRecords.TryGetValue(pKey, out List<BeaconConsentRecord>? list)
                ? list.ToArray()
                : [];
        }
    }

    public void AddReconsentRequirement(BeaconReconsentRequirement requirement)
    {
        string pKey = ParticipantScopeKey(requirement.TenantId, requirement.StudyKey, requirement.ParticipantKey);
        object gate = _locks.GetOrAdd(pKey, static _ => new object());
        lock (gate)
        {
            List<BeaconReconsentRequirement> list = _reconsentRequirements.GetOrAdd(pKey, static _ => []);
            if (!list.Any(r =>
                string.Equals(r.TemplateCode, requirement.TemplateCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.RequiredRevision, requirement.RequiredRevision, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(requirement);
            }
        }
    }

    public IReadOnlyList<BeaconReconsentRequirement> GetPendingReconsents(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey)
    {
        string pKey = ParticipantScopeKey(tenantKey, studyKey, participantKey);
        object gate = _locks.GetOrAdd(pKey, static _ => new object());
        lock (gate)
        {
            return _reconsentRequirements.TryGetValue(pKey, out List<BeaconReconsentRequirement>? list)
                ? list.Where(static r => !r.IsSatisfied).ToArray()
                : [];
        }
    }

    public void MarkWithdrawn(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        DateTimeOffset withdrawnAtUtc,
        string reason)
    {
        string pKey = ParticipantScopeKey(tenantKey, studyKey, participantKey);
        object gate = _locks.GetOrAdd(pKey, static _ => new object());
        lock (gate)
        {
            if (_consentRecords.TryGetValue(pKey, out List<BeaconConsentRecord>? list))
            {
                foreach (BeaconConsentRecord record in list)
                {
                    if (string.Equals(record.Status, "Active", StringComparison.Ordinal))
                    {
                        record.Status = "Withdrawn";
                        record.WithdrawnAtUtc = withdrawnAtUtc;
                        record.ReasonForChange = reason;
                        record.VersionIndex++;
                    }
                }
            }
        }
    }

    public void MarkIneligible(ClinicalTenantId tenantKey, ClinicalStudyId studyKey, ClinicalParticipantId participantKey)
    {
        string pKey = ParticipantScopeKey(tenantKey, studyKey, participantKey);
        lock (_locks.GetOrAdd(pKey, static _ => new object()))
        {
            _ineligibleParticipants[pKey] = true;
        }
    }

    internal TResult WithParticipantWorkflow<TResult>(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        Func<TResult> work)
    {
        string key = ParticipantScopeKey(tenantKey, studyKey, participantKey);
        lock (_locks.GetOrAdd(key, static _ => new object()))
        {
            return work();
        }
    }

    internal ParticipantEligibilityStatus GetEligibilityStatus(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey) =>
        WithParticipantWorkflow(tenantKey, studyKey, participantKey, () =>
        {
            IReadOnlyList<BeaconConsentRecord> records = GetConsentRecords(tenantKey, studyKey, participantKey);
            bool isWithdrawn = records.Any(static row => row.Status == "Withdrawn");
            BeaconConsentRecord? latestActive = records.Where(static row => row.Status == "Active")
                .OrderByDescending(static row => row.SignedAtUtc)
                .ThenByDescending(static row => row.Id)
                .FirstOrDefault();
            string[] pending = [.. GetPendingReconsents(tenantKey, studyKey, participantKey).Select(static row => row.RequiredRevision)];
            return new ParticipantEligibilityStatus(participantKey, !IsIneligible(tenantKey, studyKey, participantKey),
                latestActive is not null && !isWithdrawn, isWithdrawn, latestActive?.ConsentRevision, pending, records.Count);
        });

    public void RegisterParticipantEnrollment(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey)
    {
        if (tenantKey.IsEmpty || studyKey.IsEmpty || siteKey.IsEmpty || participantKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey, StudyKey, SiteKey, and ParticipantKey must be non-empty.");
        }

        string pKey = ParticipantScopeKey(tenantKey, studyKey, participantKey);
        _enrolledSites[pKey] = siteKey;
    }

    public bool TryResolveEnrolledSite(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        out ClinicalSiteId enrolledSite)
    {
        string pKey = ParticipantScopeKey(tenantKey, studyKey, participantKey);
        if (_enrolledSites.TryGetValue(pKey, out enrolledSite) && !enrolledSite.IsEmpty)
        {
            return true;
        }

        IReadOnlyList<BeaconConsentRecord> records = GetConsentRecords(tenantKey, studyKey, participantKey);
        BeaconConsentRecord? latestWithSite = records
            .Where(static r => !r.SiteKey.IsEmpty)
            .OrderByDescending(static r => r.SignedAtUtc)
            .ThenByDescending(static r => r.Id)
            .FirstOrDefault();
        if (latestWithSite is not null)
        {
            enrolledSite = latestWithSite.SiteKey;
            return true;
        }

        enrolledSite = default;
        return false;
    }

    public bool IsIneligible(ClinicalTenantId tenantKey, ClinicalStudyId studyKey, ClinicalParticipantId participantKey)
    {
        string pKey = ParticipantScopeKey(tenantKey, studyKey, participantKey);
        return _ineligibleParticipants.TryGetValue(pKey, out bool ineligible) && ineligible;
    }

    public (BeaconOfflineSubmissionReceipt Receipt, bool WasDuplicate) GetOrAddOfflineReceipt(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string idempotencyKey,
        Func<BeaconOfflineSubmissionReceipt> factory)
    {
        string key = OfflineReceiptKey(tenantKey, studyKey, participantKey, idempotencyKey);
        if (_offlineReceipts.TryGetValue(key, out BeaconOfflineSubmissionReceipt? existing))
        {
            return (existing, true);
        }

        BeaconOfflineSubmissionReceipt created = factory();
        BeaconOfflineSubmissionReceipt stored = _offlineReceipts.GetOrAdd(key, created);
        return (stored, !ReferenceEquals(stored, created));
    }

    public IReadOnlyList<BeaconOfflineSubmissionReceipt> ListOfflineReceipts(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey)
    {
        string prefix = $"{tenantKey.Value:D}|{studyKey.Value:D}|{participantKey.Value:D}|";
        return [.. _offlineReceipts
            .Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(kv => kv.Value)
            .OrderBy(r => r.ConfirmedAtUtc)];
    }

    public (IReadOnlyList<Guid> Studies, IReadOnlyList<Guid> Sites) ResolveParticipantContextScopes(
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey)
    {
        var studies = new HashSet<Guid>();
        var sites = new HashSet<Guid>();
        string tenantPrefix = $"{tenantKey.Value:D}|";

        foreach (KeyValuePair<string, List<BeaconConsentRecord>> entry in _consentRecords)
        {
            if (!entry.Key.StartsWith(tenantPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            object gate = _locks.GetOrAdd(entry.Key, static _ => new object());
            lock (gate)
            {
                foreach (BeaconConsentRecord record in entry.Value)
                {
                    if (record.ParticipantKey == participantKey)
                    {
                        if (!record.StudyKey.IsEmpty)
                        {
                            studies.Add(record.StudyKey.Value);
                        }

                        if (!record.SiteKey.IsEmpty)
                        {
                            sites.Add(record.SiteKey.Value);
                        }
                    }
                }
            }
        }

        if (studies.Count == 0)
        {
            foreach (string key in _templates.Keys)
            {
                if (!key.StartsWith(tenantPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string[] parts = key.Split('|');
                if (parts.Length >= 2 && Guid.TryParse(parts[1], out Guid studyGuid) && studyGuid != Guid.Empty)
                {
                    studies.Add(studyGuid);
                }
            }
        }

        return (studies.OrderBy(static g => g).ToArray(), sites.OrderBy(static g => g).ToArray());
    }

    private static string TemplateKey(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string templateCode,
        string revision,
        string locale) =>
        $"{tenantKey.Value:D}|{studyKey.Value:D}|{templateCode.Trim()}|{revision.Trim()}|{locale.Trim()}";

    private static string ParticipantScopeKey(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey) =>
        $"{tenantKey.Value:D}|{studyKey.Value:D}|{participantKey.Value:D}";

    private static string OfflineReceiptKey(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string idempotencyKey) =>
        $"{tenantKey.Value:D}|{studyKey.Value:D}|{participantKey.Value:D}|{idempotencyKey.Trim()}";
}
