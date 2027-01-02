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
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Execution;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>
/// Core Beacon subject lifecycle service backed by <see cref="BeaconDbContext"/> in schema <c>beacon</c>.
/// @req:PRD-SUB-001
/// </summary>
public sealed partial class BeaconSubjectService(
    BeaconDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<BeaconDbContext> auditService,
    IDemographicsEncryptionService encryption,
    IGxPEnrollmentService? enrollmentService = null,
    ISiteActivationGate? siteActivationGate = null,
    IGxPClinicalWriteLock? writeLock = null,
    IGxPIdentityResidencyPort? residencyPort = null) : IBeaconSubjectService
{
    private const int MinimumClinicalJustificationLength = 50;

    public async Task<Result<SubjectResponse>> CreateAsync(
        GxPCallerContext caller,
        SubjectCreateRequest request,
        string? changeReason,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.SubjectCode) || string.IsNullOrWhiteSpace(request.StudyKey))
        {
            return DomainError.Validation("INVALID_SUBJECT_REQUEST", "subject_code and study_key are required.");
        }

        string fallbackReason = !string.IsNullOrWhiteSpace(request.ChangeReason)
            ? request.ChangeReason.Trim()
            : "Initial subject screening registration";
        string effectiveReason = !string.IsNullOrWhiteSpace(changeReason)
            ? changeReason.Trim()
            : fallbackReason;

        if (writeLock is not null
            && !await writeLock.IsWritableAsync(request.StudyKey, request.SiteKey, request.SubjectCode, ct).ConfigureAwait(false))
        {
            return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{request.StudyKey}' is locked.");
        }

        if (request.IcfSigned && request.IcfSignedDate is null && request.ProtocolVersion is not null)
        {
            return SubjectErrors.SignedConsentDateRequired();
        }

        var studyCode = new BeaconStudyCode(request.StudyKey.Trim());
        var subjectCode = new BeaconSubjectCode(request.SubjectCode.Trim());
        BeaconSiteCode? siteCode = string.IsNullOrEmpty(request.SiteKey) ? null : new BeaconSiteCode(request.SiteKey.Trim());

        if (siteCode is { } screeningSite && siteActivationGate is not null)
        {
            SiteActivationStatus activation = await siteActivationGate
                .IsSiteActivatedAsync(TenantId.FromGuid(caller.TenantId.Value), studyCode.Value, screeningSite.Value, ct)
                .ConfigureAwait(false);
            if (!activation.IsActivated)
            {
                return SubjectErrors.BlockedEnrollment(screeningSite, activation.Reason);
            }
        }

        BeaconSubjectId subjectId = BeaconSubjectId.New();
        string? encryptedDemo = EncryptDemographicsPayload(caller.TenantId, subjectId, request.Demographics);

        return await db.ExecuteGxPProductWriteAsync<Result<SubjectResponse>>(async token =>
        {
            bool duplicate = await db.ClinicalSubjects
                .AsNoTracking()
                .AnyAsync(s => s.TenantId == caller.TenantId && s.SubjectCode == subjectCode, token)
                .ConfigureAwait(false);
            if (duplicate)
            {
                return DomainError.Conflict("DUPLICATE_SUBJECT_CODE", $"Subject '{subjectCode.Value}' already exists.");
            }

            int nextIndex = await ComputeNextEnrollmentIndexAsync(caller.TenantId, studyCode, token).ConfigureAwait(false);
            DateTimeOffset now = clock.UtcNow;

            Guid? kernelEnrollmentId = null;
            if (siteCode is { } assignedSite && enrollmentService is not null)
            {
                Guid candidateId = Guid.CreateVersion7();
                GxPEnrollmentRecord record = await enrollmentService.ScreenAsync(
                    caller,
                    new GxPScreenEnrollmentRequest(
                        caller.TenantId,
                        ToKernelStudyId(studyCode.Value),
                        ToKernelSiteId(assignedSite.Value),
                        new ClinicalParticipantId(candidateId),
                        subjectCode.Value,
                        effectiveReason,
                        now,
                        candidateId),
                    token).ConfigureAwait(false);
                kernelEnrollmentId = record.EnrollmentId;
            }

            var subject = ClinicalSubject.Create(
                caller.TenantId,
                subjectCode,
                studyCode,
                siteCode,
                nextIndex,
                encryptedDemo,
                request.StratFactors,
                kernelEnrollmentId,
                subjectId);
            subject.CreatedAt = now.UtcDateTime;
            subject.CreatedBy = caller.ActorId;
            subject.ReasonForChange = effectiveReason;

            await db.ClinicalSubjects.AddAsync(subject, token).ConfigureAwait(false);

            if (request.ProtocolVersion is not null)
            {
                var pvStudy = string.IsNullOrWhiteSpace(request.ProtocolVersion.StudyKey)
                    ? studyCode
                    : new BeaconStudyCode(request.ProtocolVersion.StudyKey.Trim());
                var consent = SubjectConsent.Create(
                    caller.TenantId,
                    subjectCode,
                    new ProtocolVersionRef(pvStudy, request.ProtocolVersion.VersionTag.Trim(), request.ProtocolVersion.VersionIndex),
                    request.IcfSigned,
                    request.IcfSignedDate,
                    requiresReconsent: false,
                    isPaperOverride: false);
                consent.CreatedAt = now.UtcDateTime;
                consent.CreatedBy = caller.ActorId;
                consent.ReasonForChange = effectiveReason;
                await db.SubjectConsents.AddAsync(consent, token).ConfigureAwait(false);
            }

            await StageAuditAsync(caller, "SUBJECT_CREATED", nameof(ClinicalSubject), subject.Id.ToString(), effectiveReason, new
            {
                subject_id = subjectCode.Value,
                study_id = studyCode.Value,
                site_id = siteCode?.Value,
                enrollment_index = nextIndex,
            }, now, token).ConfigureAwait(false);

            return Result<SubjectResponse>.Success(MapSubjectResponse(subject));
        }, ct).ConfigureAwait(false);
    }

    public async Task<Result<SubjectConsentResponse>> RecordConsentAsync(
        GxPCallerContext caller,
        string subjectIdOrCode,
        SubjectConsentRequest request,
        string changeReason,
        CancellationToken ct,
        string? verifiedSignerDisplayName = null,
        string? signatureTokenId = null)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);

        return await db.ExecuteGxPProductWriteAsync<Result<SubjectConsentResponse>>(async token =>
        {
            ClinicalSubject? subject = await SubjectLookup.ResolveAsync(db, caller.TenantId, subjectIdOrCode, token).ConfigureAwait(false);
            if (subject is null)
            {
                return SubjectErrors.NotFound(subjectIdOrCode);
            }

            var gate = new BeaconEligibilityGate(db);
            await gate.LockSubjectAsync(subject, token).ConfigureAwait(false);

            if (writeLock is not null
                && !await writeLock.IsWritableAsync(subject.StudyCode.Value, subject.SiteCode?.Value, subject.SubjectCode.Value, token).ConfigureAwait(false))
            {
                return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{subject.StudyCode.Value}' is locked.");
            }

            var pvStudy = new BeaconStudyCode(request.ProtocolVersion.StudyKey.Trim());
            string versionTag = request.ProtocolVersion.VersionTag.Trim();
            int versionIndex = request.ProtocolVersion.VersionIndex;
            string reason = changeReason.Trim();
            DateTimeOffset now = clock.UtcNow;

            List<SubjectConsent> subjectConsents = await db.SubjectConsents
                .Where(c => c.TenantId == caller.TenantId && c.SubjectCode == subject.SubjectCode)
                .ToListAsync(token)
                .ConfigureAwait(false);
            SubjectConsent? existing = subjectConsents.FirstOrDefault(
                c => c.ProtocolVersion.StudyCode == pvStudy
                    && c.ProtocolVersion.VersionIndex == versionIndex);

            if (request.IcfSigned && request.IcfSignedDate is null && existing?.IcfSignedDate is null)
            {
                return SubjectErrors.SignedConsentDateRequired();
            }

            SubjectConsent saved;
            if (existing is not null)
            {
                existing.MergeOrUpdate(
                    request.IcfSigned,
                    request.IcfSignedDate,
                    request.RequiresReconsent,
                    request.IsPaperOverride,
                    new ProtocolVersionRef(pvStudy, versionTag, versionIndex));
                existing.ReasonForChange = reason;
                saved = existing;
            }
            else
            {
                saved = SubjectConsent.Create(
                    caller.TenantId,
                    subject.SubjectCode,
                    new ProtocolVersionRef(pvStudy, versionTag, versionIndex),
                    request.IcfSigned,
                    request.IcfSignedDate,
                    request.RequiresReconsent,
                    request.IsPaperOverride);
                saved.CreatedAt = now.UtcDateTime;
                saved.CreatedBy = caller.ActorId;
                saved.ReasonForChange = reason;
                await db.SubjectConsents.AddAsync(saved, token).ConfigureAwait(false);
            }

            if (existing is null)
            {
                subjectConsents.Add(saved);
            }

            // A consent recorded against another study's protocol says nothing about this subject's study.
            if (pvStudy == subject.StudyCode && request.RequiresReconsent)
            {
                await gate.RequireAmendmentReconsentAsync(subject, versionTag, caller.ActorId, reason, now, token).ConfigureAwait(false);
            }
            else if (pvStudy == subject.StudyCode && (request.IcfSigned || request.IsPaperOverride))
            {
                await gate
                    .SatisfyRecordedSignatureAsync(subject, saved.ProtocolVersion, saved.IcfSignedDate, subjectConsents, reason, now, token)
                    .ConfigureAwait(false);
            }

            string effectiveSigner = string.IsNullOrWhiteSpace(verifiedSignerDisplayName)
                ? caller.ActorId
                : verifiedSignerDisplayName.Trim();
            string? effectiveTokenId = string.IsNullOrWhiteSpace(signatureTokenId)
                ? null
                : signatureTokenId.Trim();

            await StageAuditAsync(caller, "SUBJECT_CONSENT_RECORDED", nameof(SubjectConsent), saved.Id.ToString(), reason, new
            {
                subject_id = subject.SubjectCode.Value,
                version_tag = versionTag,
                version_index = versionIndex,
                icf_signed = saved.IcfSigned,
                requires_reconsent = saved.RequiresReconsent,
                verified_signer = effectiveSigner,
                signature_token_id = effectiveTokenId,
            }, now, token).ConfigureAwait(false);

            return Result<SubjectConsentResponse>.Success(MapConsentResponse(saved));
        }, ct).ConfigureAwait(false);
    }

    public async Task<Result<SubjectResponse>> AssignSiteAsync(
        GxPCallerContext caller,
        string subjectIdOrCode,
        SubjectSiteAssignmentRequest request,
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

            var targetSite = new BeaconSiteCode(request.SiteKey!.Trim());
            if (writeLock is not null
                && !await writeLock.IsWritableAsync(subject.StudyCode.Value, targetSite.Value, subject.SubjectCode.Value, token).ConfigureAwait(false))
            {
                return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{subject.StudyCode.Value}' site '{targetSite.Value}' is locked.");
            }

            if (siteActivationGate is not null)
            {
                SiteActivationStatus activation = await siteActivationGate
                    .IsSiteActivatedAsync(TenantId.FromGuid(caller.TenantId.Value), subject.StudyCode.Value, targetSite.Value, token)
                    .ConfigureAwait(false);
                if (!activation.IsActivated)
                {
                    return SubjectErrors.BlockedEnrollment(targetSite, activation.Reason);
                }
            }

            string? previousSite = subject.SiteCode?.Value;
            Result<BeaconSiteCode> assignResult = subject.AssignSite(targetSite);
            if (assignResult.IsFailure)
            {
                return assignResult.Error!;
            }

            DateTimeOffset now = clock.UtcNow;
            string reason = changeReason.Trim();
            if (subject.KernelEnrollmentId is null && enrollmentService is not null)
            {
                GxPEnrollmentRecord record = await enrollmentService.ScreenAsync(
                    caller,
                    new GxPScreenEnrollmentRequest(
                        caller.TenantId,
                        ToKernelStudyId(subject.StudyCode.Value),
                        ToKernelSiteId(targetSite.Value),
                        subject.Id.AsParticipantId(),
                        subject.SubjectCode.Value,
                        reason,
                        now),
                    token).ConfigureAwait(false);
                subject.AttachKernelEnrollment(record.EnrollmentId);
            }

            subject.ReasonForChange = reason;
            await StageAuditAsync(caller, "SUBJECT_SITE_ASSIGNED", nameof(ClinicalSubject), subject.Id.ToString(), reason, new
            {
                old_site_id = previousSite,
                site_id = targetSite.Value,
            }, now, token).ConfigureAwait(false);

            return Result<SubjectResponse>.Success(MapSubjectResponse(subject));
        }, ct).ConfigureAwait(false);
    }

    public async Task<Result<SubjectConsentResponse>> ReconsentAmendmentAsync(
        GxPCallerContext caller,
        SubjectReconsentRequest request,
        string changeReason,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);

        return await db.ExecuteGxPProductWriteAsync<Result<SubjectConsentResponse>>(async token =>
        {
            ClinicalSubject? subject = await SubjectLookup.ResolveAsync(db, caller.TenantId, request.SubjectKey, token).ConfigureAwait(false);
            if (subject is null)
            {
                return SubjectErrors.NotFound(request.SubjectKey);
            }

            var studyCode = new BeaconStudyCode(request.StudyKey.Trim());
            if (subject.StudyCode != studyCode)
            {
                return DomainError.Validation("STUDY_MISMATCH", $"Subject '{subject.SubjectCode.Value}' does not belong to study '{studyCode.Value}'.");
            }

            if (!caller.AssignedStudies.Contains("*") && !caller.AssignedStudies.Contains(subject.StudyCode.Value))
            {
                return DomainError.Forbidden("BEACON.SCOPE_DENIED", "Caller does not hold scope for this subject's study.");
            }

            bool hasAllSiteAccess = caller.AssignedSites.Contains("*")
                || (caller.AssignedSites.Count == 0 && caller.AssignedStudies.Contains("*") && !caller.IsParticipant);
            if (subject.SiteCode is { } site ? !CanAccessSite(caller, site.Value) : !hasAllSiteAccess)
            {
                return DomainError.Forbidden("BEACON.SCOPE_DENIED", "Caller does not hold scope for this subject's site.");
            }

            var gate = new BeaconEligibilityGate(db);
            await gate.LockSubjectAsync(subject, token).ConfigureAwait(false);

            if (writeLock is not null
                && !await writeLock.IsWritableAsync(studyCode.Value, subject.SiteCode?.Value, subject.SubjectCode.Value, token).ConfigureAwait(false))
            {
                return DomainError.Conflict("KERNEL_LOCK_ACTIVE", $"Clinical scope for study '{studyCode.Value}' is locked.");
            }

            DateTimeOffset now = clock.UtcNow;
            string reason = changeReason.Trim();
            var pvRef = new ProtocolVersionRef(studyCode, request.ProtocolVersion.Trim(), request.VersionIndex);

            List<SubjectConsent> subjectConsents = await db.SubjectConsents
                .Where(c => c.TenantId == caller.TenantId && c.SubjectCode == subject.SubjectCode)
                .ToListAsync(token)
                .ConfigureAwait(false);
            SubjectConsent? existing = subjectConsents.FirstOrDefault(
                c => c.ProtocolVersion.StudyCode == studyCode
                    && c.ProtocolVersion.VersionIndex == request.VersionIndex);

            SubjectConsent saved;
            if (existing is not null)
            {
                existing.MergeOrUpdate(request.IcfSigned, now, requiresReconsent: !request.IcfSigned, isPaperOverride: false, pvRef);
                existing.ReasonForChange = reason;
                saved = existing;
            }
            else
            {
                saved = SubjectConsent.Create(
                    caller.TenantId, subject.SubjectCode, pvRef, request.IcfSigned, now, requiresReconsent: !request.IcfSigned, isPaperOverride: false);
                saved.CreatedAt = now.UtcDateTime;
                saved.CreatedBy = caller.ActorId;
                saved.ReasonForChange = reason;
                await db.SubjectConsents.AddAsync(saved, token).ConfigureAwait(false);
            }

            if (existing is null)
            {
                subjectConsents.Add(saved);
            }

            if (!request.IcfSigned)
            {
                await gate.RequireAmendmentReconsentAsync(subject, pvRef.VersionTag, caller.ActorId, reason, now, token).ConfigureAwait(false);
            }
            else if (await gate.SatisfyRecordedSignatureAsync(subject, pvRef, now, subjectConsents, reason, now, token).ConfigureAwait(false)
                && subject.Status == SubjectState.ReconsentRequired)
            {
                subject.TransitionTo(SubjectState.Enrolled);
                subject.ReasonForChange = reason;
            }

            await StageAuditAsync(caller, "AMENDMENT_RECONSENT", nameof(SubjectConsent), saved.Id.ToString(), reason, new
            {
                subject_id = subject.SubjectCode.Value,
                study_id = studyCode.Value,
                protocol_version = pvRef.VersionTag,
                version_index = pvRef.VersionIndex,
                signature_type = request.SignatureType,
            }, now, token).ConfigureAwait(false);

            return Result<SubjectConsentResponse>.Success(MapConsentResponse(saved));
        }, ct).ConfigureAwait(false);
    }
}
