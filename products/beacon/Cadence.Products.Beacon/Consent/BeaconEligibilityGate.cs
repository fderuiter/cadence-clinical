using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Consent;

/// <summary>
/// Deterministic denial outcome returned by <see cref="BeaconEligibilityGate"/> when a participant submission
/// is blocked by withdrawal, ineligibility, missing consent, pending re-consent, or revision mismatch.
/// </summary>
internal sealed record BeaconGateDenial(
    int StatusCode,
    string Code,
    string Detail,
    string AuditReasonCode);

/// <summary>
/// Unified transactional eligibility gate and bidirectional staff/participant synchronizer backed by
/// <see cref="BeaconDbContext"/> in PostgreSQL schema <c>beacon</c>.
/// </summary>
internal sealed partial class BeaconEligibilityGate(BeaconDbContext db)
{
    private const string AmendmentTemplateCode = "PROTOCOL-AMENDMENT";
    private const string FallbackReconsentMarker = "AMENDMENT_RECONSENT_REQUIRED";

    private readonly BeaconDbContext _db = db ?? throw new ArgumentNullException(nameof(db));

    /// <summary>
    /// Acquires a transaction-scoped lock on the participant's eligibility scope on PostgreSQL,
    /// combining <c>pg_advisory_xact_lock</c> (serializing even when no anchor row exists yet) with
    /// <c>SELECT ... FOR UPDATE</c> on <c>beacon.beacon_participant_eligibilities</c>.
    /// </summary>
    public async Task<BeaconParticipantEligibility?> AcquireParticipantLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct)
    {
        if (_db.Database.IsNpgsql())
        {
            string lockKey = $"beacon:eligibility:{tenantKey.Value:D}:{studyKey.Value:D}:{participantKey.Value:D}";
            await _db.Database
                .ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct)
                .ConfigureAwait(false);

            return await _db.ParticipantEligibilities
                .FromSql(
                    $"""
                     SELECT *
                     FROM "beacon"."beacon_participant_eligibilities"
                     WHERE "tenant_id" = {tenantKey.Value}
                       AND "study_key" = {studyKey.Value}
                       AND "participant_key" = {participantKey.Value}
                     FOR UPDATE
                     """)
                .FirstOrDefaultAsync(ct)
                .ConfigureAwait(false);
        }

        return await _db.ParticipantEligibilities
            .FirstOrDefaultAsync(
                e => e.TenantId == tenantKey
                    && e.StudyKey == studyKey
                    && e.ParticipantKey == participantKey,
                ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Evaluates unified participant eligibility across durable tables in schema <c>beacon</c>:
    /// <c>beacon_participant_eligibilities</c>, <c>clinical_subjects</c>, <c>subject_consents</c>,
    /// <c>beacon_consent_records</c>, and <c>beacon_reconsent_requirements</c>.
    /// </summary>
    public async Task<ParticipantEligibilityStatus> EvaluateEligibilityAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        bool acquireLock,
        CancellationToken ct)
    {
        BeaconParticipantEligibility? anchor = acquireLock
            ? await AcquireParticipantLockAsync(tenantKey, studyKey, participantKey, ct).ConfigureAwait(false)
            : await _db.ParticipantEligibilities
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    e => e.TenantId == tenantKey
                        && e.StudyKey == studyKey
                        && e.ParticipantKey == participantKey,
                    ct)
                .ConfigureAwait(false);

        ClinicalSubject? subject = await FindLinkedSubjectAsync(tenantKey, studyKey, participantKey, asNoTracking: true, ct)
            .ConfigureAwait(false);

        List<BeaconConsentRecord> records = await _db.ConsentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && r.ParticipantKey == participantKey)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        List<BeaconReconsentRequirement> pendingRequirements = await _db.ReconsentRequirements
            .AsNoTracking()
            .Where(r => r.TenantId == tenantKey
                && r.StudyKey == studyKey
                && r.ParticipantKey == participantKey
                && !r.IsSatisfied)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var pendingRevisions = new List<string>(pendingRequirements.Select(static r => r.RequiredRevision));

        if (subject is not null && _db.Database.IsRelational())
        {
            List<SubjectConsent> subjectConsents = await _db.SubjectConsents
                .AsNoTracking()
                .Where(c => c.TenantId == tenantKey && c.SubjectCode == subject.SubjectCode && c.RequiresReconsent)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (SubjectConsent sc in subjectConsents.Where(c =>
                BeaconSubjectService.ToKernelStudyId(c.ProtocolVersion.StudyCode.Value) == studyKey))
            {
                if (!pendingRevisions.Contains(sc.ProtocolVersion.VersionTag, StringComparer.OrdinalIgnoreCase))
                {
                    pendingRevisions.Add(sc.ProtocolVersion.VersionTag);
                }
            }

            if (subject.Status == SubjectState.ReconsentRequired && pendingRevisions.Count == 0)
            {
                pendingRevisions.Add(FallbackReconsentMarker);
            }
        }
        else if (subject is not null && subject.Status == SubjectState.ReconsentRequired && pendingRevisions.Count == 0)
        {
            pendingRevisions.Add(FallbackReconsentMarker);
        }

        bool isWithdrawn = (anchor?.IsWithdrawn ?? false)
            || subject?.Status == SubjectState.Withdrawn
            || records.Any(static r => string.Equals(r.Status, "Withdrawn", StringComparison.Ordinal));

        bool isEligible = (anchor?.IsEligible ?? true)
            && subject?.Status != SubjectState.ScreenFailed;

        BeaconConsentRecord? latestActive = records
            .Where(static r => string.Equals(r.Status, "Active", StringComparison.Ordinal))
            .OrderByDescending(static r => r.SignedAtUtc)
            .ThenByDescending(static r => r.Id)
            .FirstOrDefault();

        return new ParticipantEligibilityStatus(
            participantKey,
            isEligible,
            latestActive is not null && !isWithdrawn,
            isWithdrawn,
            latestActive?.ConsentRevision,
            pendingRevisions.ToArray(),
            records.Count);
    }

    /// <summary>
    /// Resolves a participant's enrolled <see cref="ClinicalSiteId"/> from durable <c>clinical_subjects</c>
    /// or prior signed <c>beacon_consent_records</c>.
    /// </summary>
    public async Task<ClinicalSiteId?> ResolveEnrolledSiteAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct)
    {
        ClinicalSubject? subject = await FindLinkedSubjectAsync(tenantKey, studyKey, participantKey, asNoTracking: true, ct)
            .ConfigureAwait(false);
        if (subject is not null)
        {
            if (subject.SiteCode is { } siteCode
                && Guid.TryParse(siteCode.Value, out Guid parsedSiteId)
                && parsedSiteId != Guid.Empty)
            {
                return new ClinicalSiteId(parsedSiteId);
            }

            return null;
        }

        List<BeaconConsentRecord> records = await _db.ConsentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && r.ParticipantKey == participantKey)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        BeaconConsentRecord? latestWithSite = records
            .Where(static r => !r.SiteKey.IsEmpty)
            .OrderByDescending(static r => r.SignedAtUtc)
            .ThenByDescending(static r => r.Id)
            .FirstOrDefault();

        return latestWithSite?.SiteKey;
    }

    /// <summary>
    /// Resolves durable study and site scopes for a participant across <c>beacon_consent_records</c>,
    /// <c>clinical_subjects</c>, and <c>beacon_consent_templates</c>.
    /// </summary>
    public async Task<(IReadOnlyList<Guid> Studies, IReadOnlyList<Guid> Sites)> ResolveParticipantContextScopesAsync(
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct)
    {
        var studies = new HashSet<Guid>();
        var sites = new HashSet<Guid>();

        List<BeaconConsentRecord> records = await _db.ConsentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.ParticipantKey == participantKey)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (BeaconConsentRecord record in records)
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

        var subjectId = new BeaconSubjectId(participantKey.Value);
        List<ClinicalSubject> subjects = await _db.ClinicalSubjects
            .AsNoTracking()
            .Where(s => s.TenantId == tenantKey && (s.Id == subjectId || s.KernelEnrollmentId == participantKey.Value))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (ClinicalSubject subject in subjects)
        {
            studies.Add(BeaconSubjectService.ToKernelStudyId(subject.StudyCode.Value).Value);
            if (subject.SiteCode is { } siteCode
                && Guid.TryParse(siteCode.Value, out Guid siteGuid)
                && siteGuid != Guid.Empty)
            {
                sites.Add(siteGuid);
            }
        }

        if (studies.Count == 0)
        {
            List<ClinicalStudyId> templateStudies = await _db.ConsentTemplates
                .AsNoTracking()
                .Where(t => t.TenantId == tenantKey)
                .Select(t => t.StudyKey)
                .Distinct()
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (ClinicalStudyId studyKey in templateStudies)
            {
                if (!studyKey.IsEmpty)
                {
                    studies.Add(studyKey.Value);
                }
            }
        }

        return (studies.OrderBy(static g => g).ToArray(), sites.OrderBy(static g => g).ToArray());
    }

    /// <summary>Evaluates deterministic ePRO ingestion gate denials against a durable eligibility snapshot.</summary>
    public static BeaconGateDenial? EvaluateEproGate(ParticipantEligibilityStatus status, string? consentRevision)
    {
        BeaconGateDenial? common = EvaluateCommonGate(status, "ePRO submissions");
        if (common is not null)
        {
            return common;
        }

        string revision = consentRevision?.Trim() ?? string.Empty;
        if (revision.Length == 0
            || !string.Equals(status.ActiveConsentRevision, revision, StringComparison.OrdinalIgnoreCase))
        {
            return new BeaconGateDenial(
                409,
                "BEACON.CONSENT_REVISION_MISMATCH",
                "The ePRO submission must reference the participant's active signed consent revision.",
                "CONSENT_REVISION_MISMATCH");
        }

        return null;
    }

    /// <summary>Evaluates deterministic offline replay gate denials against a durable eligibility snapshot.</summary>
    public static BeaconGateDenial? EvaluateOfflineGate(
        ParticipantEligibilityStatus status,
        string? consentRevision,
        string? payloadHash)
    {
        BeaconGateDenial? common = EvaluateCommonGate(status, "replayed offline submissions");
        if (common is not null)
        {
            return common;
        }

        string revision = consentRevision?.Trim() ?? string.Empty;
        string trimmedHash = payloadHash?.Trim() ?? string.Empty;
        if (revision.Length == 0
            || trimmedHash.Length == 0
            || !string.Equals(status.ActiveConsentRevision, revision, StringComparison.OrdinalIgnoreCase))
        {
            return new BeaconGateDenial(
                409,
                "BEACON.CONSENT_REVISION_OR_PAYLOAD_INVALID",
                "The submission requires a payload hash and the participant's active signed consent revision.",
                "CONSENT_REVISION_OR_PAYLOAD_INVALID");
        }

        return null;
    }

    private static BeaconGateDenial? EvaluateCommonGate(ParticipantEligibilityStatus status, string targetLabel)
    {
        if (status.IsWithdrawn)
        {
            return new BeaconGateDenial(
                403,
                "BEACON.CONSENT_WITHDRAWN",
                $"Participant consent has been withdrawn; {targetLabel} are rejected while prior evidence is preserved.",
                "CONSENT_WITHDRAWN");
        }

        if (!status.IsEligible)
        {
            return new BeaconGateDenial(
                403,
                "BEACON.PARTICIPANT_INELIGIBLE",
                $"Participant eligibility has been revoked; {targetLabel} are rejected.",
                "PARTICIPANT_INELIGIBLE");
        }

        if (!status.HasActiveConsent)
        {
            return new BeaconGateDenial(
                403,
                "BEACON.CONSENT_REQUIRED",
                $"Active informed consent is required prior to accepting {targetLabel}.",
                "CONSENT_REQUIRED");
        }

        if (status.PendingReconsentRevisions.Count > 0)
        {
            return new BeaconGateDenial(
                409,
                "BEACON.RECONSENT_REQUIRED",
                $"Pending protocol amendment re-consent required ({string.Join(", ", status.PendingReconsentRevisions)}).",
                "RECONSENT_REQUIRED");
        }

        return null;
    }

    private async Task MarkActiveConsentRecordsWithdrawnAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        DateTimeOffset withdrawnAtUtc,
        string reason,
        CancellationToken ct)
    {
        List<BeaconConsentRecord> activeRecords = await _db.ConsentRecords
            .Where(r => r.TenantId == tenantKey
                && r.StudyKey == studyKey
                && r.ParticipantKey == participantKey
                && r.Status == "Active")
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (BeaconConsentRecord record in activeRecords)
        {
            // BEAC-NFR-704: preserve SignatureReceiptId, DocumentDigestSha256, and AuditBlockHash intact.
            record.Status = "Withdrawn";
            record.WithdrawnAtUtc = withdrawnAtUtc;
            record.ReasonForChange = reason;
            record.VersionIndex++;
        }
    }

    private async Task<ClinicalSubject?> FindLinkedSubjectAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        bool asNoTracking,
        CancellationToken ct)
    {
        var subjectId = new BeaconSubjectId(participantKey.Value);
        IQueryable<ClinicalSubject> query = asNoTracking ? _db.ClinicalSubjects.AsNoTracking() : _db.ClinicalSubjects;
        List<ClinicalSubject> candidates = await query
            .Where(s => s.TenantId == tenantKey && (s.Id == subjectId || s.KernelEnrollmentId == participantKey.Value))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return candidates.FirstOrDefault(s => BeaconSubjectService.ToKernelStudyId(s.StudyCode.Value) == studyKey);
    }
}
