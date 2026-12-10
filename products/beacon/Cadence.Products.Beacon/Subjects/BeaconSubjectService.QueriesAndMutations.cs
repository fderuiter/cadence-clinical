using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Beacon.Contracts;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Subjects;

public sealed partial class BeaconSubjectService
{
    public async Task<Result<SubjectResponse>> AdvanceStateAsync(
        GxPCallerContext caller,
        string subjectIdOrCode,
        SubjectStateUpdateRequest request,
        string changeReason,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);

        string targetRaw = request.Target?.Trim() ?? string.Empty;
        if (!SubjectStateCodec.TryParse(targetRaw, out SubjectState targetState))
        {
            return SubjectErrors.InvalidStateTransition("UNKNOWN", targetRaw);
        }

        return await db.ExecuteGxPProductWriteAsync<Result<SubjectResponse>>(async token =>
        {
            ClinicalSubject? subject = await SubjectLookup.ResolveAsync(db, caller.TenantId, subjectIdOrCode, token).ConfigureAwait(false);
            if (subject is null)
            {
                return SubjectErrors.NotFound(subjectIdOrCode);
            }

            if (writeLock is not null
                && !await writeLock.IsWritableAsync(subject.StudyCode.Value, subject.SiteCode?.Value, subject.SubjectCode.Value, token).ConfigureAwait(false))
            {
                return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{subject.StudyCode.Value}' is locked.");
            }

            Result<SubjectState> check = SubjectTransitionGraph.Guard(subject.Status, targetState);
            if (check.IsFailure)
            {
                return check.Error!;
            }

            string trimmedReason = changeReason.Trim();
            if (targetState == SubjectState.Unblinded && trimmedReason.Length < MinimumClinicalJustificationLength)
            {
                return SubjectErrors.UnblindingReasonTooShort(MinimumClinicalJustificationLength);
            }

            if (targetState == SubjectState.Withdrawn && trimmedReason.Length < MinimumClinicalJustificationLength)
            {
                return SubjectErrors.WithdrawalReasonTooShort(MinimumClinicalJustificationLength);
            }

            if (targetState == SubjectState.Enrolled)
            {
                if (subject.SiteCode is not { } assignedSite)
                {
                    return SubjectErrors.BlockedEnrollment(null);
                }

                if (atlasCompliance is not null)
                {
                    ComplianceStatusResponse status = await atlasCompliance
                        .GetComplianceStatusAsync(caller.TenantId, assignedSite.Value, subject.StudyCode.Value, "SITE_ACTIVATION", token)
                        .ConfigureAwait(false);
                    if (!status.IsComplete)
                    {
                        return SubjectErrors.BlockedEnrollment(assignedSite);
                    }
                }
            }

            DateTimeOffset now = clock.UtcNow;
            SubjectState previous = subject.Status;
            subject.TransitionTo(targetState);
            subject.ReasonForChange = trimmedReason;

            if (targetState == SubjectState.Unblinded)
            {
                subject.RecordUnblinding(caller.ActorId, trimmedReason, now);
            }

            if (subject.KernelEnrollmentId is { } enrollmentId
                && enrollmentService is not null
                && TryMapKernelStatus(targetState, out GxPEnrollmentStatus kernelTarget))
            {
                await enrollmentService.ChangeStatusAsync(
                    caller,
                    new GxPChangeEnrollmentStatusRequest(caller.TenantId, enrollmentId, kernelTarget, trimmedReason, now),
                    token).ConfigureAwait(false);
            }

            string auditAction = targetState == SubjectState.Unblinded
                ? "TRANSITION_UNBLINDED"
                : "SUBJECT_STATE_CHANGED";
            await RecordAuditAsync(caller, auditAction, nameof(ClinicalSubject), subject.Id.ToString(), trimmedReason, new
            {
                from_status = SubjectStateCodec.ToCode(previous),
                to_status = SubjectStateCodec.ToCode(targetState),
            }, now, token).ConfigureAwait(false);

            return Result<SubjectResponse>.Success(MapSubjectResponse(subject));
        }, ct).ConfigureAwait(false);
    }

    public async Task<Result<SubjectResponse>> UpdateDemographicsAsync(
        GxPCallerContext caller,
        string subjectIdOrCode,
        SubjectDemographicsUpdateRequest request,
        string changeReason,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);

        return await db.ExecuteGxPProductWriteAsync<Result<SubjectResponse>>(async token =>
        {
            ClinicalSubject? subject = await SubjectLookup.ResolveAsync(db, caller.TenantId, subjectIdOrCode, token).ConfigureAwait(false);
            if (subject is null)
            {
                return SubjectErrors.NotFound(subjectIdOrCode);
            }

            if (writeLock is not null
                && !await writeLock.IsWritableAsync(subject.StudyCode.Value, subject.SiteCode?.Value, subject.SubjectCode.Value, token).ConfigureAwait(false))
            {
                return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{subject.StudyCode.Value}' is locked.");
            }

            string? encrypted = EncryptDemographicsPayload(request.Demographics);
            Result<bool> updateResult = subject.UpdateDemographics(encrypted, request.StratFactors);
            if (updateResult.IsFailure)
            {
                return updateResult.Error!;
            }

            string reason = changeReason.Trim();
            subject.ReasonForChange = reason;
            await RecordAuditAsync(caller, "SUBJECT_DEMOGRAPHICS_UPDATED", nameof(ClinicalSubject), subject.Id.ToString(), reason, new
            {
                demographics_updated = encrypted is not null,
                strat_factors_updated = request.StratFactors is not null,
            }, clock.UtcNow, token).ConfigureAwait(false);

            return Result<SubjectResponse>.Success(MapSubjectResponse(subject));
        }, ct).ConfigureAwait(false);
    }

    public async Task<Result<SubjectResponse>> DeleteDemographicsAsync(
        GxPCallerContext caller,
        string subjectIdOrCode,
        string changeReason,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);

        return await db.ExecuteGxPProductWriteAsync<Result<SubjectResponse>>(async token =>
        {
            ClinicalSubject? subject = await SubjectLookup.ResolveAsync(db, caller.TenantId, subjectIdOrCode, token).ConfigureAwait(false);
            if (subject is null)
            {
                return SubjectErrors.NotFound(subjectIdOrCode);
            }

            if (writeLock is not null
                && !await writeLock.IsWritableAsync(subject.StudyCode.Value, subject.SiteCode?.Value, subject.SubjectCode.Value, token).ConfigureAwait(false))
            {
                return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{subject.StudyCode.Value}' is locked.");
            }

            Result<bool> clearResult = subject.ClearDemographics();
            if (clearResult.IsFailure)
            {
                return clearResult.Error!;
            }

            string reason = changeReason.Trim();
            subject.ReasonForChange = reason;
            await RecordAuditAsync(caller, "SUBJECT_DEMOGRAPHICS_DELETED", nameof(ClinicalSubject), subject.Id.ToString(), reason, new
            {
                demographics_cleared = true,
            }, clock.UtcNow, token).ConfigureAwait(false);

            return Result<SubjectResponse>.Success(MapSubjectResponse(subject));
        }, ct).ConfigureAwait(false);
    }

    public async Task<Result<SubjectDetailResponse>> GetDetailAsync(
        GxPCallerContext caller,
        string subjectIdOrCode,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);

        ClinicalSubject? subject = await SubjectLookup.ResolveAsync(db, caller.TenantId, subjectIdOrCode, ct).ConfigureAwait(false);
        if (subject is null)
        {
            return SubjectErrors.NotFound(subjectIdOrCode);
        }

        if (!caller.AssignedStudies.Contains("*") && !caller.AssignedStudies.Contains(subject.StudyCode.Value))
        {
            return DomainError.Forbidden("BEACON.SCOPE_DENIED", "Caller does not hold scope for this subject's study.");
        }

        if (subject.SiteCode is { } site && !CanAccessSite(caller, site.Value))
        {
            return DomainError.Forbidden("BEACON.SCOPE_DENIED", "Caller does not hold scope for this subject's site.");
        }

        List<SubjectConsent> consents = await db.SubjectConsents
            .AsNoTracking()
            .Where(c => c.TenantId == caller.TenantId && c.SubjectCode == subject.SubjectCode)
            .OrderBy(c => c.ProtocolVersion.VersionIndex)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        SubjectResponse summary = MapSubjectResponse(subject);
        return Result<SubjectDetailResponse>.Success(new SubjectDetailResponse(
            summary.Id,
            summary.SubjectKey,
            summary.StudyKey,
            summary.SiteKey,
            summary.EnrollmentIndex,
            summary.Status,
            summary.Demographics,
            summary.StratFactors,
            summary.Version,
            Arm: null,
            summary.KernelEnrollmentId,
            consents.Select(MapConsentResponse).ToList()));
    }

    public async Task<Result<SubjectListResponse>> ListAsync(
        GxPCallerContext caller,
        string? studyKey,
        string? siteKey,
        string? status,
        int? limit,
        int? offset,
        string? query,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(studyKey))
        {
            return DomainError.Validation("STUDY_KEY_REQUIRED", "study_id (or study_key) query parameter is required.");
        }

        var studyCode = new BeaconStudyCode(studyKey.Trim());
        IQueryable<ClinicalSubject> q = BuildScopedQuery(caller, studyCode, siteKey);

        if (!string.IsNullOrWhiteSpace(status) && SubjectStateCodec.TryParse(status, out SubjectState parsedStatus))
        {
            q = q.Where(s => s.Status == parsedStatus);
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            string pattern = query.Trim();
            List<ClinicalSubject> allMatches = await q.OrderBy(s => s.EnrollmentIndex).ToListAsync(ct).ConfigureAwait(false);
            allMatches = allMatches
                .Where(s => s.SubjectCode.Value.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                .ToList();
            int safeLimit = Math.Clamp(limit ?? 50, 1, 200);
            int safeOffset = Math.Max(offset ?? 0, 0);
            List<SubjectResponse> page = allMatches.Skip(safeOffset).Take(safeLimit).Select(MapSubjectResponse).ToList();
            return Result<SubjectListResponse>.Success(new SubjectListResponse(page, allMatches.Count, safeLimit, safeOffset));
        }

        int total = await q.CountAsync(ct).ConfigureAwait(false);
        int boundedLimit = Math.Clamp(limit ?? 50, 1, 200);
        int boundedOffset = Math.Max(offset ?? 0, 0);
        List<ClinicalSubject> items = await q
            .OrderBy(s => s.EnrollmentIndex)
            .Skip(boundedOffset)
            .Take(boundedLimit)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return Result<SubjectListResponse>.Success(new SubjectListResponse(
            items.Select(MapSubjectResponse).ToList(), total, boundedLimit, boundedOffset));
    }

    public async Task<Result<SubjectCountsResponse>> GetCountsAsync(
        GxPCallerContext caller,
        string? studyKey,
        string? siteKey,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(studyKey))
        {
            return DomainError.Validation("STUDY_KEY_REQUIRED", "study_id (or study_key) query parameter is required.");
        }

        var studyCode = new BeaconStudyCode(studyKey.Trim());
        List<SubjectState> states = await BuildScopedQuery(caller, studyCode, siteKey)
            .Select(s => s.Status)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (SubjectState state in states)
        {
            string code = SubjectStateCodec.ToCode(state);
            counts[code] = counts.TryGetValue(code, out int c) ? c + 1 : 1;
        }

        return Result<SubjectCountsResponse>.Success(new SubjectCountsResponse(counts, states.Count));
    }

    public async Task<(string StudyKey, string? SiteKey, string SubjectCode)?> GetSubjectLockScopeAsync(
        GxPCallerContext caller,
        string subjectIdOrCode,
        CancellationToken ct)
    {
        ClinicalSubject? subject = await SubjectLookup.ResolveAsync(db, caller.TenantId, subjectIdOrCode, ct).ConfigureAwait(false);
        return subject is null ? null : (subject.StudyCode.Value, subject.SiteCode?.Value, subject.SubjectCode.Value);
    }

    private IQueryable<ClinicalSubject> BuildScopedQuery(GxPCallerContext caller, BeaconStudyCode studyCode, string? siteKey)
    {
        IQueryable<ClinicalSubject> q = db.ClinicalSubjects
            .AsNoTracking()
            .Where(s => s.TenantId == caller.TenantId && s.StudyCode == studyCode);

        if (!string.IsNullOrWhiteSpace(siteKey))
        {
            var site = new BeaconSiteCode(siteKey.Trim());
            q = q.Where(s => s.SiteCode == site);
        }
        else if (!caller.AssignedSites.Contains("*") && caller.AssignedSites.Count > 0)
        {
            List<BeaconSiteCode> allowed = caller.AssignedSites.Select(s => new BeaconSiteCode(s)).ToList();
            q = q.Where(s => s.SiteCode != null && allowed.Contains(s.SiteCode.Value));
        }

        return q;
    }

    private async Task<int> ComputeNextEnrollmentIndexAsync(ClinicalTenantId tenantId, BeaconStudyCode studyCode, CancellationToken ct)
    {
        int? maxIndex = await db.ClinicalSubjects
            .Where(s => s.TenantId == tenantId && s.StudyCode == studyCode)
            .Select(s => (int?)s.EnrollmentIndex)
            .MaxAsync(ct)
            .ConfigureAwait(false);
        return maxIndex.HasValue ? maxIndex.Value + 1 : 0;
    }

    private async Task ClearOtherReconsentRequirementsAsync(
        ClinicalTenantId tenantId,
        BeaconSubjectCode subjectCode,
        BeaconStudyCode studyCode,
        int exceptVersionIndex,
        string reason,
        CancellationToken ct)
    {
        List<SubjectConsent> others = await db.SubjectConsents
            .Where(c => c.TenantId == tenantId
                && c.SubjectCode == subjectCode
                && c.RequiresReconsent)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (SubjectConsent other in others.Where(c =>
            c.ProtocolVersion.StudyCode == studyCode
            && c.ProtocolVersion.VersionIndex != exceptVersionIndex))
        {
            other.ClearReconsentRequirement();
            other.ReasonForChange = reason;
        }
    }

    private string? EncryptDemographicsPayload(DemographicsPayload? payload)
    {
        if (payload is null)
        {
            return null;
        }

        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (payload.Name is not null) dict["name"] = payload.Name;
        if (payload.Birthdate is not null) dict["birthdate"] = payload.Birthdate;
        if (payload.Gender is not null) dict["gender"] = payload.Gender;
        if (payload.Race is not null) dict["race"] = payload.Race;
        return dict.Count == 0 ? null : encryption.Encrypt(dict);
    }

    private SubjectResponse MapSubjectResponse(ClinicalSubject subject)
    {
        IReadOnlyDictionary<string, object?>? demographics = string.IsNullOrEmpty(subject.EncryptedDemographics)
            ? null
            : encryption.Decrypt(subject.EncryptedDemographics);
        return new SubjectResponse(
            subject.Id.Value,
            subject.SubjectCode.Value,
            subject.StudyCode.Value,
            subject.SiteCode?.Value,
            subject.EnrollmentIndex,
            SubjectStateCodec.ToCode(subject.Status),
            demographics,
            subject.StratFactors,
            subject.VersionIndex,
            subject.KernelEnrollmentId);
    }

    private static SubjectConsentResponse MapConsentResponse(SubjectConsent consent) =>
        new(
            consent.Id.Value,
            consent.SubjectCode.Value,
            new ProtocolVersionPayload(
                consent.ProtocolVersion.StudyCode.Value,
                consent.ProtocolVersion.VersionTag,
                consent.ProtocolVersion.VersionIndex),
            consent.IcfSigned,
            consent.IcfSignedDate,
            consent.RequiresReconsent,
            consent.IsPaperOverride,
            consent.VersionIndex);

    private Task RecordAuditAsync(
        GxPCallerContext caller,
        string action,
        string entityName,
        string entityId,
        string reason,
        object changes,
        DateTimeOffset now,
        CancellationToken ct) =>
        auditService.AppendAsync(new GxPAuditEntryInput(
            caller.TenantId,
            caller.ActorId,
            action,
            entityName,
            entityId,
            reason,
            JsonSerializer.Serialize(changes),
            now), ct);

    private static bool CanAccessSite(GxPCallerContext caller, string siteCode) =>
        caller.AssignedSites.Contains("*")
        || caller.AssignedSites.Contains(siteCode)
        || (caller.AssignedSites.Count == 0 && caller.AssignedStudies.Contains("*"));

    private static bool TryMapKernelStatus(SubjectState state, out GxPEnrollmentStatus mapped)
    {
        switch (state)
        {
            case SubjectState.Screening: mapped = GxPEnrollmentStatus.Screening; return true;
            case SubjectState.ScreenFailed: mapped = GxPEnrollmentStatus.ScreenFailed; return true;
            case SubjectState.Enrolled: mapped = GxPEnrollmentStatus.Enrolled; return true;
            case SubjectState.Randomized: mapped = GxPEnrollmentStatus.Randomized; return true;
            case SubjectState.Active: mapped = GxPEnrollmentStatus.Active; return true;
            case SubjectState.Completed: mapped = GxPEnrollmentStatus.Completed; return true;
            case SubjectState.Withdrawn: mapped = GxPEnrollmentStatus.Withdrawn; return true;
            default: mapped = default; return false;
        }
    }

    internal static ClinicalStudyId ToKernelStudyId(string studyCode) =>
        Guid.TryParse(studyCode.Trim(), out Guid parsed) && parsed != Guid.Empty
            ? new ClinicalStudyId(parsed)
            : new ClinicalStudyId(CreateDeterministicGuid($"study:{studyCode.Trim().ToUpperInvariant()}"));

    internal static ClinicalSiteId ToKernelSiteId(string siteCode) =>
        Guid.TryParse(siteCode.Trim(), out Guid parsed) && parsed != Guid.Empty
            ? new ClinicalSiteId(parsed)
            : new ClinicalSiteId(CreateDeterministicGuid($"site:{siteCode.Trim().ToUpperInvariant()}"));

    private static Guid CreateDeterministicGuid(string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        Span<byte> bytes = hash.AsSpan(0, 16);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }
}
