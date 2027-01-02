using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Core.GxP.Identity;
using Cadence.Kernel;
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
/// Every identifier one participant is known by in a study. <see cref="CanonicalKey"/> names the advisory lock and new rows;
/// <see cref="Keys"/> finds the rows written under either identifier.
/// </summary>
internal sealed record BeaconParticipantIdentity(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalParticipantId CanonicalKey,
    IReadOnlyList<ClinicalParticipantId> Keys)
{
    /// <summary>Builds the identity of a staff-managed subject, whose own identifier never changes.</summary>
    public static BeaconParticipantIdentity ForSubject(ClinicalSubject subject)
    {
        ClinicalParticipantId canonical = subject.Id.AsParticipantId();
        ClinicalParticipantId[] keys = subject.KernelEnrollmentId is { } enrollmentId && enrollmentId != canonical.Value
            ? [canonical, new ClinicalParticipantId(enrollmentId)]
            : [canonical];
        return new BeaconParticipantIdentity(
            subject.TenantId, BeaconSubjectService.ToKernelStudyId(subject.StudyCode.Value), canonical, keys);
    }
}

/// <summary>The identity a transaction has locked, with the eligibility anchors it holds <c>FOR UPDATE</c>.</summary>
internal sealed record BeaconParticipantLock(
    BeaconParticipantIdentity Identity,
    IReadOnlyList<BeaconParticipantEligibility> Anchors);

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
    /// Resolves every identifier one participant is known by in a study. Staff routes address a participant by
    /// the subject identifier while a participant token can carry <see cref="ClinicalSubject.KernelEnrollmentId"/>,
    /// so both must reach the same lock and the same rows.
    /// </summary>
    public async Task<BeaconParticipantIdentity> ResolveIdentityAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct)
    {
        ClinicalSubject? subject = await FindLinkedSubjectAsync(tenantKey, studyKey, participantKey, asNoTracking: true, ct)
            .ConfigureAwait(false);
        return subject is null
            ? new BeaconParticipantIdentity(tenantKey, studyKey, participantKey, [participantKey])
            : BeaconParticipantIdentity.ForSubject(subject);
    }

    /// <summary>
    /// Acquires a transaction-scoped lock on the participant's eligibility scope on PostgreSQL,
    /// combining <c>pg_advisory_xact_lock</c> (serializing even when no anchor row exists yet) with
    /// <c>SELECT ... FOR UPDATE</c> on <c>beacon.beacon_participant_eligibilities</c>. The lock key is the canonical
    /// participant identifier, so a writer that holds the enrollment identifier waits for one that holds the subject identifier.
    /// </summary>
    public async Task<BeaconParticipantLock> AcquireParticipantLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct)
    {
        BeaconParticipantIdentity identity = await ResolveIdentityAsync(tenantKey, studyKey, participantKey, ct).ConfigureAwait(false);
        return await AcquireParticipantLockAsync(identity, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Locks the participant behind <paramref name="subject"/> and reloads the tracked row, so a state change that
    /// committed while this writer waited is seen before the caller decides anything from it.
    /// </summary>
    public async Task LockSubjectAsync(ClinicalSubject subject, CancellationToken ct)
    {
        await AcquireParticipantLockAsync(BeaconParticipantIdentity.ForSubject(subject), ct).ConfigureAwait(false);
        await _db.Entry(subject).ReloadAsync(ct).ConfigureAwait(false);
    }

    private async Task<BeaconParticipantLock> AcquireParticipantLockAsync(BeaconParticipantIdentity identity, CancellationToken ct)
    {
        if (_db.Database.IsNpgsql())
        {
            string lockKey = $"beacon:eligibility:{identity.TenantKey.Value:D}:{identity.StudyKey.Value:D}:{identity.CanonicalKey.Value:D}";
            await _db.Database
                .ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct)
                .ConfigureAwait(false);

            Guid[] keys = [.. identity.Keys.Select(static k => k.Value)];
            List<BeaconParticipantEligibility> locked = await _db.ParticipantEligibilities
                .FromSql(
                    $"""
                     SELECT *
                     FROM "beacon"."beacon_participant_eligibilities"
                     WHERE "tenant_id" = {identity.TenantKey.Value}
                       AND "study_key" = {identity.StudyKey.Value}
                       AND "participant_key" = ANY({keys})
                     FOR UPDATE
                     """)
                .ToListAsync(ct)
                .ConfigureAwait(false);
            return new BeaconParticipantLock(identity, locked);
        }

        List<BeaconParticipantEligibility> anchors = await _db.ParticipantEligibilities
            .Where(e => e.TenantId == identity.TenantKey
                && e.StudyKey == identity.StudyKey
                && identity.Keys.Contains(e.ParticipantKey))
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return new BeaconParticipantLock(identity, anchors);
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
        BeaconParticipantIdentity identity;
        IReadOnlyList<BeaconParticipantEligibility> anchors;
        if (acquireLock)
        {
            (identity, anchors) = await AcquireParticipantLockAsync(tenantKey, studyKey, participantKey, ct).ConfigureAwait(false);
        }
        else
        {
            identity = await ResolveIdentityAsync(tenantKey, studyKey, participantKey, ct).ConfigureAwait(false);
            anchors = await _db.ParticipantEligibilities
                .AsNoTracking()
                .Where(e => e.TenantId == tenantKey
                    && e.StudyKey == studyKey
                    && identity.Keys.Contains(e.ParticipantKey))
                .ToListAsync(ct)
                .ConfigureAwait(false);
        }

        // Read again rather than reuse the row that named the lock: its status may have changed while this caller waited.
        ClinicalSubject? subject = await FindLinkedSubjectAsync(tenantKey, studyKey, participantKey, asNoTracking: true, ct)
            .ConfigureAwait(false);

        List<BeaconConsentRecord> records = await LoadConsentRecordsAsync(identity, ct).ConfigureAwait(false);

        List<string> pendingRevisions = await FindPendingReconsentAsync(identity, subject, records, ct).ConfigureAwait(false);

        bool isWithdrawn = anchors.Any(static a => a.IsWithdrawn)
            || subject?.Status == SubjectState.Withdrawn
            || records.Any(static r => string.Equals(r.Status, "Withdrawn", StringComparison.Ordinal));

        bool isEligible = anchors.All(static a => a.IsEligible)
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

    /// <summary>Loads a participant's signed consent records under every identifier the participant is known by.</summary>
    public Task<List<BeaconConsentRecord>> LoadConsentRecordsAsync(BeaconParticipantIdentity identity, CancellationToken ct) =>
        _db.ConsentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == identity.TenantKey
                && r.StudyKey == identity.StudyKey
                && identity.Keys.Contains(r.ParticipantKey))
            .ToListAsync(ct);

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
            if (subject.SiteCode is { } siteCode && !string.IsNullOrWhiteSpace(siteCode.Value))
            {
                return BeaconSubjectService.ToKernelSiteId(siteCode.Value);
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
    /// Resolves durable paired <c>(study_id, site_id)</c> scopes for a participant across
    /// <c>clinical_subjects</c> and <c>beacon_consent_records</c> without scanning unrelated tenant templates.
    /// </summary>
    public async Task<(IReadOnlyList<Guid> Studies, IReadOnlyList<Guid> Sites, IReadOnlyList<EdgeParticipantStudyAssignment> StudyAssignments)> ResolveParticipantContextScopesAsync(
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct)
    {
        var studySiteMap = new Dictionary<Guid, Guid?>();

        List<BeaconConsentRecord> records = await _db.ConsentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.ParticipantKey == participantKey)
            .OrderBy(r => r.SignedAtUtc)
            .ThenBy(r => r.Id)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (BeaconConsentRecord record in records)
        {
            if (record.StudyKey.IsEmpty)
            {
                continue;
            }

            if (!record.SiteKey.IsEmpty)
            {
                studySiteMap[record.StudyKey.Value] = record.SiteKey.Value;
            }
            else
            {
                studySiteMap.TryAdd(record.StudyKey.Value, null);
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
            Guid studyGuid = BeaconSubjectService.ToKernelStudyId(subject.StudyCode.Value).Value;
            if (studyGuid == Guid.Empty)
            {
                continue;
            }

            if (subject.SiteCode is { } siteCode && !string.IsNullOrWhiteSpace(siteCode.Value))
            {
                ClinicalSiteId resolvedSite = BeaconSubjectService.ToKernelSiteId(siteCode.Value);
                if (!resolvedSite.IsEmpty)
                {
                    studySiteMap[studyGuid] = resolvedSite.Value;
                    continue;
                }
            }

            studySiteMap.TryAdd(studyGuid, null);
        }

        EdgeParticipantStudyAssignment[] assignments = studySiteMap
            .OrderBy(static kvp => kvp.Key)
            .Select(static kvp => new EdgeParticipantStudyAssignment(
                new StudyId(kvp.Key),
                kvp.Value.HasValue ? new SiteId(kvp.Value.Value) : null))
            .ToArray();

        Guid[] studies = assignments.Select(static a => a.StudyId.Value).ToArray();
        Guid[] sites = assignments
            .Where(static a => a.SiteId.HasValue)
            .Select(static a => a.SiteId!.Value.Value)
            .Distinct()
            .OrderBy(static g => g)
            .ToArray();

        return (studies, sites, assignments);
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
        BeaconParticipantIdentity identity,
        DateTimeOffset withdrawnAtUtc,
        string reason,
        CancellationToken ct)
    {
        List<BeaconConsentRecord> activeRecords = await _db.ConsentRecords
            .Where(r => r.TenantId == identity.TenantKey
                && r.StudyKey == identity.StudyKey
                && identity.Keys.Contains(r.ParticipantKey)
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
