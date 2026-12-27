using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Consent;

/// <summary>
/// Re-consent requirements: what a participant still has to sign, and which signature settles it.
/// A signature settles a requirement when it is for the required revision or for a revision of the same form
/// that was pinned later (kernel specification §7.5: a newer consent resolves every pending transition it covers).
/// </summary>
internal sealed partial class BeaconEligibilityGate
{
    /// <summary>Records that a participant must sign <paramref name="requiredRevision"/> before further study activity.</summary>
    /// <returns>The identifier of the open <see cref="BeaconReconsentRequirement"/> row.</returns>
    public async Task<Guid> RequireReconsentAsync(
        BeaconParticipantIdentity participant,
        string templateCode,
        string requiredRevision,
        string actorId,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        (BeaconParticipantIdentity identity, _) = await AcquireParticipantLockAsync(participant, ct).ConfigureAwait(false);

        List<BeaconReconsentRequirement> matches = await _db.ReconsentRequirements
            .Where(r => r.TenantId == identity.TenantKey
                && r.StudyKey == identity.StudyKey
                && identity.Keys.Contains(r.ParticipantKey))
            .ToListAsync(ct)
            .ConfigureAwait(false);
        matches.RemoveAll(r => !Same(r.TemplateCode, templateCode) || !Same(r.RequiredRevision, requiredRevision));

        foreach (BeaconReconsentRequirement match in matches)
        {
            match.IsSatisfied = false;
            match.SatisfiedAtUtc = null;
            match.ReasonForChange = reason;
            match.VersionIndex++;
        }

        if (matches.Count > 0)
        {
            return matches[0].Id;
        }

        var requirement = new BeaconReconsentRequirement
        {
            Id = Guid.CreateVersion7(),
            TenantId = identity.TenantKey,
            StudyKey = identity.StudyKey,
            ParticipantKey = identity.CanonicalKey,
            TemplateCode = templateCode,
            RequiredRevision = requiredRevision,
            IsSatisfied = false,
            RequestedAtUtc = now,
            CreatedAt = now.UtcDateTime,
            CreatedBy = actorId,
            ReasonForChange = reason,
            VersionIndex = 1,
        };
        _db.ReconsentRequirements.Add(requirement);
        return requirement.Id;
    }

    /// <summary>Records a protocol amendment that staff flagged for <paramref name="subject"/> as an open requirement.</summary>
    public Task RequireAmendmentReconsentAsync(
        ClinicalSubject subject,
        string protocolVersionTag,
        string actorId,
        string reason,
        DateTimeOffset now,
        CancellationToken ct) =>
        RequireReconsentAsync(
            BeaconParticipantIdentity.ForSubject(subject), AmendmentTemplateCode, protocolVersionTag.Trim(), actorId, reason, now, ct);

    /// <summary>
    /// Settles the requirements covered by a signature that staff recorded, or that eConsent reported, for a protocol
    /// version. Requirements for a later version stay open.
    /// </summary>
    /// <param name="subject">Subject whose signature was recorded.</param>
    /// <param name="signed">Protocol version that was signed.</param>
    /// <param name="signedAtUtc">When the participant signed, if known.</param>
    /// <param name="subjectConsents">The subject's consents as the caller now has them, tracked and unsaved changes included.</param>
    /// <param name="reason">Documented reason for the change.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="ct">Request cancellation token.</param>
    /// <returns><c>true</c> when the participant has nothing left to sign.</returns>
    public async Task<bool> SatisfyRecordedSignatureAsync(
        ClinicalSubject subject,
        ProtocolVersionRef signed,
        DateTimeOffset? signedAtUtc,
        IReadOnlyCollection<SubjectConsent> subjectConsents,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var identity = BeaconParticipantIdentity.ForSubject(subject);
        SubjectConsent[] studyConsents = [.. subjectConsents.Where(c => c.ProtocolVersion.StudyCode == signed.StudyCode)];
        ConsentFormCatalog catalog = await LoadCatalogAsync(identity, ct).ConfigureAwait(false);
        List<BeaconReconsentRequirement> open = await LoadOpenRequirementsAsync(identity, ct).ConfigureAwait(false);

        HashSet<string> coveredTags = CoveredVersionTags(studyConsents, [signed.VersionTag]);
        foreach (BeaconReconsentRequirement requirement in open.Where(r => Same(r.TemplateCode, AmendmentTemplateCode)
            ? coveredTags.Contains(r.RequiredRevision)
            : catalog.IsSettledByProtocolSignature(r.TemplateCode, r.RequiredRevision, signed.VersionTag, signedAtUtc)))
        {
            Satisfy(requirement, now, reason);
        }

        foreach (SubjectConsent covered in studyConsents.Where(c =>
            c.RequiresReconsent && c.ProtocolVersion.VersionIndex < signed.VersionIndex))
        {
            covered.ClearReconsentRequirement();
            covered.ReasonForChange = reason;
        }

        List<BeaconConsentRecord> records = await LoadConsentRecordsAsync(identity, ct).ConfigureAwait(false);
        return open.TrueForAll(static r => r.IsSatisfied)
            && !studyConsents.Any(static c => c.RequiresReconsent)
            && catalog.FindUnsignedMandatedRevisions(records, studyConsents).Count == 0;
    }

    /// <summary>
    /// Settles the requirements covered by a consent form the participant has just signed, and returns a subject on
    /// re-consent hold to <see cref="SubjectState.Enrolled"/> once nothing is left to sign. A signature that settles
    /// none of the open requirements changes nothing, so signing an earlier form again cannot lift the hold. A hold
    /// that names no revision stays until staff name one or release it, because nothing says which form lifts it.
    /// </summary>
    /// <param name="signedRecord">The consent record being captured in this transaction.</param>
    /// <param name="protocolVersion">Protocol version the signed form was pinned for.</param>
    /// <param name="reason">Documented reason for the change.</param>
    /// <param name="ct">Request cancellation token.</param>
    public async Task SatisfyReconsentAsync(
        BeaconConsentRecord signedRecord,
        string protocolVersion,
        string reason,
        CancellationToken ct)
    {
        ClinicalSubject? subject = await FindLinkedSubjectAsync(
            signedRecord.TenantId, signedRecord.StudyKey, signedRecord.ParticipantKey, asNoTracking: false, ct).ConfigureAwait(false);
        BeaconParticipantIdentity identity = subject is null
            ? new BeaconParticipantIdentity(signedRecord.TenantId, signedRecord.StudyKey, signedRecord.ParticipantKey, [signedRecord.ParticipantKey])
            : BeaconParticipantIdentity.ForSubject(subject);

        ConsentFormCatalog catalog = await LoadCatalogAsync(identity, ct).ConfigureAwait(false);
        List<BeaconReconsentRequirement> open = await LoadOpenRequirementsAsync(identity, ct).ConfigureAwait(false);
        List<SubjectConsent> studyConsents = await LoadSubjectConsentsAsync(subject, identity, asNoTracking: false, ct).ConfigureAwait(false);

        HashSet<string> coveredTags = CoveredVersionTags(studyConsents, [signedRecord.ConsentRevision, protocolVersion]);
        bool settledAny = false;
        foreach (BeaconReconsentRequirement requirement in open.Where(r =>
            Same(r.TemplateCode, AmendmentTemplateCode)
                ? coveredTags.Contains(r.RequiredRevision)
                : catalog.Covers(signedRecord, r.TemplateCode, r.RequiredRevision)))
        {
            Satisfy(requirement, signedRecord.SignedAtUtc, reason);
            settledAny = true;
        }

        foreach (SubjectConsent flagged in studyConsents.Where(c =>
            c.RequiresReconsent && coveredTags.Contains(c.ProtocolVersion.VersionTag)))
        {
            flagged.ClearReconsentRequirement();
            flagged.ReasonForChange = reason;
            settledAny = true;
        }

        if (subject is null || subject.Status != SubjectState.ReconsentRequired)
        {
            return;
        }

        List<BeaconConsentRecord> records = await LoadConsentRecordsAsync(identity, ct).ConfigureAwait(false);
        settledAny |= catalog.FindUnsignedMandatedRevisions(records, studyConsents).Contains(signedRecord.ConsentRevision, StringComparer.OrdinalIgnoreCase);
        records.Add(signedRecord);
        if (settledAny
            && open.TrueForAll(static r => r.IsSatisfied)
            && !studyConsents.Exists(static c => c.RequiresReconsent)
            && catalog.FindUnsignedMandatedRevisions(records, studyConsents).Count == 0
            && subject.TransitionTo(SubjectState.Enrolled).IsSuccess)
        {
            subject.ReasonForChange = reason;
        }
    }

    /// <summary>Lists everything the participant still has to sign, or a marker when a hold names no revision.</summary>
    private async Task<List<string>> FindPendingReconsentAsync(
        BeaconParticipantIdentity identity,
        ClinicalSubject? subject,
        IReadOnlyCollection<BeaconConsentRecord> records,
        CancellationToken ct)
    {
        List<string> required = await _db.ReconsentRequirements
            .AsNoTracking()
            .Where(r => r.TenantId == identity.TenantKey
                && r.StudyKey == identity.StudyKey
                && identity.Keys.Contains(r.ParticipantKey)
                && !r.IsSatisfied)
            .Select(static r => r.RequiredRevision)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        List<SubjectConsent> studyConsents = await LoadSubjectConsentsAsync(subject, identity, asNoTracking: true, ct).ConfigureAwait(false);
        ConsentFormCatalog catalog = await LoadCatalogAsync(identity, ct).ConfigureAwait(false);

        List<string> pending = [.. required
            .Concat(studyConsents.Where(static c => c.RequiresReconsent).Select(static c => c.ProtocolVersion.VersionTag))
            .Concat(catalog.FindUnsignedMandatedRevisions(records, studyConsents))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

        if (pending.Count == 0 && subject?.Status == SubjectState.ReconsentRequired)
        {
            pending.Add(FallbackReconsentMarker);
        }

        return pending;
    }

    private Task<List<BeaconReconsentRequirement>> LoadOpenRequirementsAsync(BeaconParticipantIdentity identity, CancellationToken ct) =>
        _db.ReconsentRequirements
            .Where(r => r.TenantId == identity.TenantKey
                && r.StudyKey == identity.StudyKey
                && identity.Keys.Contains(r.ParticipantKey)
                && !r.IsSatisfied)
            .ToListAsync(ct);

    private async Task<List<SubjectConsent>> LoadSubjectConsentsAsync(
        ClinicalSubject? subject,
        BeaconParticipantIdentity identity,
        bool asNoTracking,
        CancellationToken ct)
    {
        if (subject is null || !_db.Database.IsRelational())
        {
            return [];
        }

        IQueryable<SubjectConsent> query = asNoTracking ? _db.SubjectConsents.AsNoTracking() : _db.SubjectConsents;
        List<SubjectConsent> consents = await query
            .Where(c => c.TenantId == identity.TenantKey && c.SubjectCode == subject.SubjectCode)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        consents.RemoveAll(c => BeaconSubjectService.ToKernelStudyId(c.ProtocolVersion.StudyCode.Value) != identity.StudyKey);
        return consents;
    }

    private async Task<ConsentFormCatalog> LoadCatalogAsync(BeaconParticipantIdentity identity, CancellationToken ct)
    {
        List<PinnedForm> pinned = await _db.ConsentTemplates
            .AsNoTracking()
            .Where(t => t.TenantId == identity.TenantKey && t.StudyKey == identity.StudyKey)
            .Select(static t => new PinnedForm(
                t.TemplateCode, t.ConsentRevision, t.ProtocolVersion, t.RequiresReconsent, t.CreatedAt, t.PublishedAtUtc))
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return new ConsentFormCatalog(pinned);
    }

    /// <summary>
    /// The protocol version tags a signature covers: the ones it names, and any earlier version by
    /// <see cref="ProtocolVersionRef.VersionIndex"/>, the only recorded order between protocol versions.
    /// </summary>
    private static HashSet<string> CoveredVersionTags(IReadOnlyCollection<SubjectConsent> studyConsents, IEnumerable<string> signedTags)
    {
        var covered = new HashSet<string>(
            signedTags.Where(static t => !string.IsNullOrWhiteSpace(t)).Select(static t => t.Trim()),
            StringComparer.OrdinalIgnoreCase);
        int signedIndex = studyConsents
            .Where(c => covered.Contains(c.ProtocolVersion.VersionTag))
            .Select(static c => c.ProtocolVersion.VersionIndex)
            .DefaultIfEmpty(int.MinValue)
            .Max();
        covered.UnionWith(studyConsents
            .Where(c => c.ProtocolVersion.VersionIndex < signedIndex)
            .Select(static c => c.ProtocolVersion.VersionTag));
        return covered;
    }

    private static void Satisfy(BeaconReconsentRequirement requirement, DateTimeOffset satisfiedAtUtc, string reason)
    {
        requirement.IsSatisfied = true;
        requirement.SatisfiedAtUtc = satisfiedAtUtc;
        requirement.ReasonForChange = reason;
        requirement.VersionIndex++;
    }

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private sealed record PinnedForm(
        string TemplateCode,
        string ConsentRevision,
        string ProtocolVersion,
        bool RequiresReconsent,
        DateTime CreatedAt,
        DateTimeOffset PublishedAtUtc);

    /// <summary>One revision of a consent form across its locales.</summary>
    private sealed record FormRevision(
        string TemplateCode,
        string ConsentRevision,
        HashSet<string> ProtocolVersions,
        bool MandatesReconsent,
        DateTime FirstPinnedUtc,
        DateTimeOffset LastPublishedUtc);

    /// <summary>
    /// A study's pinned consent forms. Revision labels carry no order, so a revision counts as later than another
    /// only when it was first pinned later; re-pinning a locale does not move it.
    /// </summary>
    private sealed class ConsentFormCatalog(IEnumerable<PinnedForm> pinned)
    {
        private readonly FormRevision[] _revisions = [.. pinned
            .GroupBy(
                static p => (p.TemplateCode.ToUpperInvariant(), p.ConsentRevision.ToUpperInvariant()),
                static (_, locales) =>
                {
                    PinnedForm[] all = [.. locales];
                    return new FormRevision(
                        all[0].TemplateCode,
                        all[0].ConsentRevision,
                        all.Select(static l => l.ProtocolVersion).ToHashSet(StringComparer.OrdinalIgnoreCase),
                        all.Any(static l => l.RequiresReconsent),
                        all.Min(static l => l.CreatedAt),
                        all.Max(static l => l.PublishedAtUtc));
                })];

        /// <summary>Whether signing <paramref name="signed"/> settles a requirement for a revision of a form.</summary>
        public bool Covers(BeaconConsentRecord signed, string templateCode, string requiredRevision) =>
            Same(signed.TemplateCode, templateCode)
            && (Same(signed.ConsentRevision, requiredRevision)
                || (Find(templateCode, signed.ConsentRevision) is { } signedForm
                    && Find(templateCode, requiredRevision) is { } requiredForm
                    && signedForm.FirstPinnedUtc > requiredForm.FirstPinnedUtc));

        /// <summary>
        /// Whether a signature recorded against a protocol version settles a form revision pinned for that version. When
        /// the form was revised again under the same protocol version, only a signature made after this revision existed counts.
        /// A revision that is not pinned has no protocol version to compare, so its label has to match.
        /// </summary>
        public bool IsSettledByProtocolSignature(
            string templateCode,
            string requiredRevision,
            string signedVersionTag,
            DateTimeOffset? signedAtUtc) =>
            Find(templateCode, requiredRevision) is { } required
                ? required.ProtocolVersions.Contains(signedVersionTag)
                    && (signedAtUtc?.UtcDateTime >= required.FirstPinnedUtc
                        || !_revisions.Any(r => r != required
                            && Same(r.TemplateCode, required.TemplateCode)
                            && r.ProtocolVersions.Contains(signedVersionTag)))
                : Same(requiredRevision, signedVersionTag);

        /// <summary>
        /// Revisions pinned as requiring re-consent that this participant has not signed (PRD-SUB-007, PRD-SYS-179).
        /// They apply to a participant who holds an active consent to the same form, and to one who had already
        /// consented to the study when a different form was published. Someone who has not consented yet is refused
        /// for that reason instead.
        /// </summary>
        public IReadOnlyList<string> FindUnsignedMandatedRevisions(
            IReadOnlyCollection<BeaconConsentRecord> records,
            IReadOnlyCollection<SubjectConsent> studyConsents)
        {
            BeaconConsentRecord[] active = [.. records.Where(static r => string.Equals(r.Status, "Active", StringComparison.Ordinal))];
            if (active.Length == 0)
            {
                return [];
            }

            DateTimeOffset firstConsentUtc = active.Min(static r => r.SignedAtUtc);
            SubjectConsent[] recorded = [.. studyConsents.Where(static c => !c.RequiresReconsent && (c.IcfSigned || c.IsPaperOverride))];

            return [.. _revisions
                .Where(required => required.MandatesReconsent
                    && (active.Any(r => Same(r.TemplateCode, required.TemplateCode)) || firstConsentUtc <= required.LastPublishedUtc)
                    && !active.Any(r => Covers(r, required.TemplateCode, required.ConsentRevision))
                    && !recorded.Any(c => IsSettledByProtocolSignature(
                        required.TemplateCode, required.ConsentRevision, c.ProtocolVersion.VersionTag, c.IcfSignedDate)))
                .Select(static required => required.ConsentRevision)];
        }

        private FormRevision? Find(string templateCode, string consentRevision) =>
            _revisions.FirstOrDefault(r => Same(r.TemplateCode, templateCode) && Same(r.ConsentRevision, consentRevision));
    }
}
