using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Security;

/// <summary>
/// Single-responsibility staff site-scope guard for Cadence Beacon (<c>BEAC-NFR-701</c>).
/// Resolves participant site membership strictly within PostgreSQL schema <c>beacon</c>
/// (<c>clinical_subjects</c> and <c>beacon_consent_records</c>) with zero cross-schema SQL joins
/// and fails closed for non-wildcard site-scoped callers.
/// </summary>
internal sealed class BeaconStaffSiteScopeGuard(BeaconDbContext db, BeaconEligibilityGate? gate = null)
{
    private readonly BeaconDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly BeaconEligibilityGate _gate = gate ?? new BeaconEligibilityGate(db ?? throw new ArgumentNullException(nameof(db)));

    /// <summary>
    /// Returns <see langword="true"/> when the staff caller holds explicit wildcard site access (<c>"*"</c>).
    /// </summary>
    public static bool HasWildcardSiteAccess(GxPCallerContext caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return !caller.IsParticipant && caller.AssignedSites.Contains("*");
    }

    /// <summary>
    /// Resolves the canonical clinical write-lock scope for a Beacon participant within schema <c>beacon</c>
    /// (<c>clinical_subjects</c> matched by <c>Id</c> or <c>KernelEnrollmentId</c>, falling back to
    /// <paramref name="explicitSiteKey"/> or <c>beacon_consent_records</c> for site). Never passes a participant GUID
    /// as <c>subjectCode</c>.
    /// </summary>
    public async Task<BeaconParticipantLockScope> ResolveParticipantLockScopeAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        ClinicalSiteId? explicitSiteKey,
        CancellationToken ct)
    {
        string studyCode = studyKey.ToString();
        if (tenantKey.IsEmpty || studyKey.IsEmpty || participantKey.IsEmpty)
        {
            string? fallbackSite = explicitSiteKey is { IsEmpty: false } s ? s.ToString() : null;
            return new BeaconParticipantLockScope(studyCode, fallbackSite, SubjectCode: null, EnrollmentId: null);
        }

        var subjectId = new BeaconSubjectId(participantKey.Value);
        List<ClinicalSubject> candidates = await _db.ClinicalSubjects
            .AsNoTracking()
            .Where(s => s.TenantId == tenantKey && (s.Id == subjectId || s.KernelEnrollmentId == participantKey.Value))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        ClinicalSubject? linkedSubject = candidates.FirstOrDefault(
            s => BeaconSubjectService.ToKernelStudyId(s.StudyCode.Value) == studyKey);
        if (linkedSubject is null && candidates.Count == 1 && !Guid.TryParse(candidates[0].StudyCode.Value, out _))
        {
            linkedSubject = candidates[0];
        }

        string? siteCode;
        if (linkedSubject?.SiteCode is { } subjectSite && !string.IsNullOrWhiteSpace(subjectSite.Value))
        {
            string trimmed = subjectSite.Value.Trim();
            siteCode = Guid.TryParse(trimmed, out Guid parsedGuid) && parsedGuid != Guid.Empty
                ? parsedGuid.ToString("D")
                : trimmed;
        }
        else if (explicitSiteKey is { IsEmpty: false } explicitSite)
        {
            siteCode = explicitSite.ToString();
        }
        else
        {
            ClinicalSiteId? enrolledSite = await _gate
                .ResolveEnrolledSiteAsync(tenantKey, studyKey, participantKey, ct)
                .ConfigureAwait(false);
            siteCode = enrolledSite is { IsEmpty: false } siteId ? siteId.ToString() : null;
        }

        Guid? enrollmentId = null;
        if (linkedSubject?.KernelEnrollmentId is { } kernelEnrollmentId && kernelEnrollmentId != Guid.Empty)
        {
            enrollmentId = kernelEnrollmentId;
        }
        else if (linkedSubject is null)
        {
            enrollmentId = participantKey.Value;
        }

        string? subjectCode = linkedSubject is not null && !string.IsNullOrWhiteSpace(linkedSubject.SubjectCode.Value)
            ? linkedSubject.SubjectCode.Value.Trim()
            : null;

        return new BeaconParticipantLockScope(studyCode, siteCode, subjectCode, enrollmentId);
    }

    /// <summary>
    /// Resolves the participant's authoritative site code within schema <c>beacon</c>,
    /// supporting both non-GUID <see cref="ClinicalSubject.SiteCode"/> values and GUID <see cref="BeaconConsentRecord.SiteKey"/> values.
    /// </summary>
    public async Task<string?> ResolveAuthoritativeSiteCodeAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct)
    {
        if (tenantKey.IsEmpty || studyKey.IsEmpty || participantKey.IsEmpty)
        {
            return null;
        }

        var subjectId = new BeaconSubjectId(participantKey.Value);
        List<ClinicalSubject> candidates = await _db.ClinicalSubjects
            .AsNoTracking()
            .Where(s => s.TenantId == tenantKey && (s.Id == subjectId || s.KernelEnrollmentId == participantKey.Value))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        ClinicalSubject? linkedSubject = candidates.FirstOrDefault(
            s => BeaconSubjectService.ToKernelStudyId(s.StudyCode.Value) == studyKey);

        if (linkedSubject?.SiteCode is { } subjectSite && !string.IsNullOrWhiteSpace(subjectSite.Value))
        {
            string trimmed = subjectSite.Value.Trim();
            return Guid.TryParse(trimmed, out Guid parsedGuid) && parsedGuid != Guid.Empty
                ? parsedGuid.ToString("D")
                : trimmed;
        }

        ClinicalSiteId? enrolledSite = await _gate
            .ResolveEnrolledSiteAsync(tenantKey, studyKey, participantKey, ct)
            .ConfigureAwait(false);

        return enrolledSite is { IsEmpty: false } siteId ? siteId.ToString() : null;
    }

    /// <summary>
    /// Verifies that a staff caller is authorized to access a specific participant's site.
    /// Non-wildcard callers fail closed when <c>AssignedSites</c> is empty, the participant's site cannot be resolved,
    /// or the resolved site is not authorized by <paramref name="scopeGuard"/> / <see cref="GxPCallerContext.AssignedSites"/>.
    /// </summary>
    public async Task<bool> CanAccessParticipantAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        IGxPScopeGuard? scopeGuard,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.IsParticipant || string.IsNullOrWhiteSpace(caller.ActorId) || tenantKey.IsEmpty || studyKey.IsEmpty || participantKey.IsEmpty)
        {
            return false;
        }

        if (HasWildcardSiteAccess(caller))
        {
            return true;
        }

        if (caller.AssignedSites.Count == 0)
        {
            return false;
        }

        string? siteCode = await ResolveAuthoritativeSiteCodeAsync(tenantKey, studyKey, participantKey, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(siteCode))
        {
            return false;
        }

        return scopeGuard is not null
            ? scopeGuard.CanAccessSite(caller, siteCode)
            : caller.AssignedSites.Contains(siteCode);
    }

    /// <summary>
    /// Service-layer defense-in-depth site-scope check for staff participant mutations.
    /// Throws <see cref="UnauthorizedAccessException"/> when the caller is not authorized for the participant's site.
    /// </summary>
    public async Task EnsureStaffCanAccessParticipantAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.IsParticipant)
        {
            throw new UnauthorizedAccessException("Participant callers cannot perform staff consent or eligibility mutations.");
        }

        bool allowed = await CanAccessParticipantAsync(caller, tenantKey, studyKey, participantKey, scopeGuard: null, ct)
            .ConfigureAwait(false);
        if (!allowed)
        {
            throw new UnauthorizedAccessException("Staff caller is not authorized for the participant's assigned site.");
        }
    }

    /// <summary>
    /// Resolves all <see cref="ClinicalParticipantId"/> values in schema <c>beacon</c> for <paramref name="studyKey"/>
    /// whose recorded site (<c>clinical_subjects.site_code</c> or <c>beacon_consent_records.site_key</c>)
    /// is within <paramref name="caller"/>'s <c>AssignedSites</c>.
    /// Returns <see langword="null"/> when the caller has wildcard (<c>"*"</c>) site access (no site filter required).
    /// </summary>
    public async Task<HashSet<ClinicalParticipantId>?> ResolveAuthorizedParticipantKeysAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (HasWildcardSiteAccess(caller))
        {
            return null;
        }

        var authorized = new HashSet<ClinicalParticipantId>();
        if (caller.IsParticipant || caller.AssignedSites.Count == 0 || tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return authorized;
        }

        var assignedSiteStrings = new HashSet<string>(
            caller.AssignedSites.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var assignedSiteIds = new HashSet<ClinicalSiteId>();
        foreach (string rawSite in assignedSiteStrings)
        {
            if (Guid.TryParse(rawSite, out Guid parsedGuid) && parsedGuid != Guid.Empty)
            {
                assignedSiteIds.Add(new ClinicalSiteId(parsedGuid));
            }
        }

        if (assignedSiteIds.Count > 0)
        {
            List<ClinicalParticipantId> consentParticipants = await _db.ConsentRecords
                .AsNoTracking()
                .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && assignedSiteIds.Contains(r.SiteKey))
                .Select(r => r.ParticipantKey)
                .Distinct()
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (ClinicalParticipantId pid in consentParticipants)
            {
                authorized.Add(pid);
            }
        }

        var subjects = await _db.ClinicalSubjects
            .AsNoTracking()
            .Where(s => s.TenantId == tenantKey && s.SiteCode != null)
            .Select(s => new { s.Id, s.KernelEnrollmentId, s.StudyCode, s.SiteCode })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (var subject in subjects)
        {
            if (BeaconSubjectService.ToKernelStudyId(subject.StudyCode.Value) != studyKey)
            {
                continue;
            }

            string siteVal = subject.SiteCode!.Value.Value.Trim();
            bool siteMatches = assignedSiteStrings.Contains(siteVal)
                || (Guid.TryParse(siteVal, out Guid siteGuid) && siteGuid != Guid.Empty && assignedSiteIds.Contains(new ClinicalSiteId(siteGuid)));
            if (!siteMatches)
            {
                continue;
            }

            authorized.Add(subject.Id.AsParticipantId());
            if (subject.KernelEnrollmentId is { } kernelId && kernelId != Guid.Empty)
            {
                authorized.Add(new ClinicalParticipantId(kernelId));
            }
        }

        return authorized;
    }
}

/// <summary>Canonical study, site, subject, and Kernel enrollment scope for a Beacon participant write-lock check.</summary>
internal readonly record struct BeaconParticipantLockScope(
    string StudyCode,
    string? SiteCode,
    string? SubjectCode,
    Guid? EnrollmentId);
