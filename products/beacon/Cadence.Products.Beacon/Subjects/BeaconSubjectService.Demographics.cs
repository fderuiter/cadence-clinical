using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Security;

namespace Cadence.Products.Beacon.Subjects;

public sealed partial class BeaconSubjectService
{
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

            if (await EnsureDemographicsResidencyAsync(caller.TenantId, token).ConfigureAwait(false) is { } residencyError)
            {
                return residencyError;
            }

            string? encrypted = EncryptDemographicsPayload(caller.TenantId, subject.Id, request.Demographics);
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

            // Clearing demographics intentionally bypasses the residency mismatch check (no encryption or decryption
            // occurs) so out-of-region personal data can always be remediated/erased, consistent with Kernel DSAR erasure.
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

    public async Task<Result<SubjectDemographicsRevealResponse>> RevealDemographicsAsync(
        GxPCallerContext caller,
        string subjectIdOrCode,
        string changeReason,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);

        return await db.ExecuteGxPProductWriteAsync<Result<SubjectDemographicsRevealResponse>>(async token =>
        {
            ClinicalSubject? subject = await SubjectLookup.ResolveAsync(db, caller.TenantId, subjectIdOrCode, token).ConfigureAwait(false);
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

            if (await EnsureDemographicsResidencyAsync(caller.TenantId, token).ConfigureAwait(false) is { } residencyError)
            {
                return residencyError;
            }

            if (string.IsNullOrEmpty(subject.EncryptedDemographics))
            {
                return SubjectErrors.DemographicsNotFound(subjectIdOrCode);
            }

            Dictionary<string, object?> demographics;
            try
            {
                demographics = encryption.Decrypt(
                    caller.TenantId,
                    subject.Id,
                    subject.EncryptedDemographics);
            }
            catch (DemographicsDecryptionFailedException)
            {
                return SubjectErrors.DemographicsDecryptionFailed();
            }

            DateTimeOffset now = clock.UtcNow;
            string reason = changeReason.Trim();
            if (encryption.RequiresEnvelopeUpgrade(subject.EncryptedDemographics))
            {
                string upgradedEnvelope = encryption.Encrypt(caller.TenantId, subject.Id, demographics);
                subject.UpgradeEncryptedDemographics(upgradedEnvelope);
                subject.ReasonForChange = reason;
            }

            List<string> disclosedFields = demographics.Keys
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToList();

            await RecordAuditAsync(caller, "SUBJECT_DEMOGRAPHICS_REVEALED", nameof(ClinicalSubject), subject.Id.ToString(), reason, new
            {
                subject_id = subject.SubjectCode.Value,
                study_id = subject.StudyCode.Value,
                site_id = subject.SiteCode?.Value,
                disclosed_fields = disclosedFields,
            }, now, token).ConfigureAwait(false);

            return Result<SubjectDemographicsRevealResponse>.Success(new SubjectDemographicsRevealResponse(
                subject.Id.Value,
                subject.SubjectCode.Value,
                subject.StudyCode.Value,
                subject.SiteCode?.Value,
                demographics,
                disclosedFields,
                now));
        }, ct).ConfigureAwait(false);
    }

    private async Task<DomainError?> EnsureDemographicsResidencyAsync(
        ClinicalTenantId tenantId,
        CancellationToken ct)
    {
        if (residencyPort is null)
        {
            return null;
        }

        GxPResidencyCheckResult check = await residencyPort.EnsureResidencyAsync(tenantId, ct).ConfigureAwait(false);
        return check.IsAllowed
            ? null
            : DomainError.Conflict(
                "BEACON.RESIDENCY_MISMATCH",
                check.Reason ?? "Tenant data residency does not match the active deployment region.");
    }

    private string? EncryptDemographicsPayload(
        ClinicalTenantId tenantId,
        BeaconSubjectId subjectId,
        DemographicsPayload? payload)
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
        return dict.Count == 0 ? null : encryption.Encrypt(tenantId, subjectId, dict);
    }
}
