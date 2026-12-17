using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Consent;

internal sealed partial class BeaconEligibilityGate
{
    /// <summary>
    /// Atomically records participant consent withdrawal inside an active <c>ExecuteGxPProductWriteAsync</c>
    /// transaction: upserts the eligibility anchor (even when zero consent rows exist), marks any active
    /// consent records as <c>Withdrawn</c> without altering signed evidence, and transitions any matching
    /// <see cref="ClinicalSubject"/> to <see cref="SubjectState.Withdrawn"/>.
    /// </summary>
    public async Task RecordWithdrawalAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string actorId,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        BeaconParticipantEligibility? anchor = await AcquireParticipantLockAsync(tenantKey, studyKey, participantKey, ct)
            .ConfigureAwait(false);

        if (anchor is null)
        {
            _db.ParticipantEligibilities.Add(new BeaconParticipantEligibility
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantKey,
                StudyKey = studyKey,
                ParticipantKey = participantKey,
                IsWithdrawn = true,
                WithdrawnAtUtc = now,
                WithdrawalReason = reason,
                IsEligible = true,
                CreatedAt = now.UtcDateTime,
                CreatedBy = actorId,
                ReasonForChange = reason,
                VersionIndex = 1,
            });
        }
        else
        {
            anchor.IsWithdrawn = true;
            anchor.WithdrawnAtUtc ??= now;
            anchor.WithdrawalReason = reason;
            anchor.ReasonForChange = reason;
            anchor.VersionIndex++;
        }

        await MarkActiveConsentRecordsWithdrawnAsync(tenantKey, studyKey, participantKey, now, reason, ct)
            .ConfigureAwait(false);

        ClinicalSubject? subject = await FindLinkedSubjectAsync(tenantKey, studyKey, participantKey, asNoTracking: false, ct)
            .ConfigureAwait(false);
        if (subject is not null
            && subject.Status != SubjectState.Withdrawn
            && subject.TransitionTo(SubjectState.Withdrawn).IsSuccess)
        {
            subject.ReasonForChange = reason;
        }
    }

    /// <summary>
    /// Atomically revokes participant eligibility inside an active <c>ExecuteGxPProductWriteAsync</c>
    /// transaction by upserting <see cref="BeaconParticipantEligibility"/> with <c>IsEligible = false</c>.
    /// </summary>
    public async Task RevokeEligibilityAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string actorId,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        BeaconParticipantEligibility? anchor = await AcquireParticipantLockAsync(tenantKey, studyKey, participantKey, ct)
            .ConfigureAwait(false);

        if (anchor is null)
        {
            _db.ParticipantEligibilities.Add(new BeaconParticipantEligibility
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantKey,
                StudyKey = studyKey,
                ParticipantKey = participantKey,
                IsWithdrawn = false,
                IsEligible = false,
                RevokedAtUtc = now,
                RevocationReason = reason,
                CreatedAt = now.UtcDateTime,
                CreatedBy = actorId,
                ReasonForChange = reason,
                VersionIndex = 1,
            });
        }
        else
        {
            anchor.IsEligible = false;
            anchor.RevokedAtUtc ??= now;
            anchor.RevocationReason = reason;
            anchor.ReasonForChange = reason;
            anchor.VersionIndex++;
        }
    }

    /// <summary>
    /// Synchronizes staff <see cref="ClinicalSubject"/> transitions to <see cref="SubjectState.Withdrawn"/>
    /// or <see cref="SubjectState.ScreenFailed"/> into <c>beacon.beacon_participant_eligibilities</c> and
    /// <c>beacon.beacon_consent_records</c> inside the caller's GxP write transaction.
    /// </summary>
    public async Task SynchronizeSubjectStateAsync(
        ClinicalSubject subject,
        SubjectState targetState,
        string actorId,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (targetState is not (SubjectState.Withdrawn or SubjectState.ScreenFailed))
        {
            return;
        }

        ClinicalParticipantId participantKey = subject.Id.AsParticipantId();
        ClinicalStudyId studyKey = BeaconSubjectService.ToKernelStudyId(subject.StudyCode.Value);

        if (targetState == SubjectState.Withdrawn)
        {
            await RecordWithdrawalAsync(subject.TenantId, studyKey, participantKey, actorId, reason, now, ct)
                .ConfigureAwait(false);
        }
        else if (targetState == SubjectState.ScreenFailed)
        {
            await RevokeEligibilityAsync(subject.TenantId, studyKey, participantKey, actorId, reason, now, ct)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Synchronizes staff <c>ReconsentAmendmentAsync</c> mutations into <c>beacon.beacon_reconsent_requirements</c>
    /// inside the caller's GxP write transaction.
    /// </summary>
    public async Task SynchronizeSubjectReconsentAsync(
        ClinicalSubject subject,
        string protocolVersionTag,
        bool requiresReconsent,
        string actorId,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        ClinicalParticipantId participantKey = subject.Id.AsParticipantId();
        ClinicalStudyId studyKey = BeaconSubjectService.ToKernelStudyId(subject.StudyCode.Value);
        string requiredRevision = protocolVersionTag.Trim();

        await AcquireParticipantLockAsync(subject.TenantId, studyKey, participantKey, ct).ConfigureAwait(false);

        List<BeaconReconsentRequirement> existing = await _db.ReconsentRequirements
            .Where(r => r.TenantId == subject.TenantId
                && r.StudyKey == studyKey
                && r.ParticipantKey == participantKey)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (requiresReconsent)
        {
            BeaconReconsentRequirement? match = existing.FirstOrDefault(r =>
                string.Equals(r.RequiredRevision, requiredRevision, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                match.IsSatisfied = false;
                match.SatisfiedAtUtc = null;
                match.ReasonForChange = reason;
                match.VersionIndex++;
            }
            else
            {
                _db.ReconsentRequirements.Add(new BeaconReconsentRequirement
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = subject.TenantId,
                    StudyKey = studyKey,
                    ParticipantKey = participantKey,
                    TemplateCode = AmendmentTemplateCode,
                    RequiredRevision = requiredRevision,
                    IsSatisfied = false,
                    RequestedAtUtc = now,
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = actorId,
                    ReasonForChange = reason,
                    VersionIndex = 1,
                });
            }

            return;
        }

        foreach (BeaconReconsentRequirement req in existing.Where(static r => !r.IsSatisfied))
        {
            req.IsSatisfied = true;
            req.SatisfiedAtUtc = now;
            req.ReasonForChange = reason;
            req.VersionIndex++;
        }
    }

    /// <summary>
    /// Marks matching unsatisfied <see cref="BeaconReconsentRequirement"/> rows as satisfied and clears
    /// pending <see cref="SubjectConsent.RequiresReconsent"/> flags when a participant signs a consent revision.
    /// </summary>
    public async Task SatisfyReconsentAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string templateCode,
        string consentRevision,
        DateTimeOffset signedAtUtc,
        string reason,
        CancellationToken ct)
    {
        List<BeaconReconsentRequirement> pending = await _db.ReconsentRequirements
            .Where(r => r.TenantId == tenantKey
                && r.StudyKey == studyKey
                && r.ParticipantKey == participantKey
                && !r.IsSatisfied)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (BeaconReconsentRequirement req in pending)
        {
            bool templateMatches = string.Equals(req.TemplateCode, templateCode, StringComparison.OrdinalIgnoreCase)
                || string.Equals(req.TemplateCode, AmendmentTemplateCode, StringComparison.OrdinalIgnoreCase);
            if (templateMatches && string.Equals(req.RequiredRevision, consentRevision, StringComparison.OrdinalIgnoreCase))
            {
                req.IsSatisfied = true;
                req.SatisfiedAtUtc = signedAtUtc;
                req.ReasonForChange = reason;
                req.VersionIndex++;
            }
        }

        if (pending.All(static r => r.IsSatisfied))
        {
            ClinicalSubject? subject = await FindLinkedSubjectAsync(tenantKey, studyKey, participantKey, asNoTracking: false, ct)
                .ConfigureAwait(false);
            if (subject is not null)
            {
                if (_db.Database.IsRelational())
                {
                    List<SubjectConsent> consents = await _db.SubjectConsents
                        .Where(c => c.TenantId == tenantKey && c.SubjectCode == subject.SubjectCode && c.RequiresReconsent)
                        .ToListAsync(ct)
                        .ConfigureAwait(false);
                    foreach (SubjectConsent sc in consents.Where(c =>
                        BeaconSubjectService.ToKernelStudyId(c.ProtocolVersion.StudyCode.Value) == studyKey))
                    {
                        sc.ClearReconsentRequirement();
                        sc.ReasonForChange = reason;
                    }
                }

                if (subject.Status == SubjectState.ReconsentRequired
                    && subject.TransitionTo(SubjectState.Enrolled).IsSuccess)
                {
                    subject.ReasonForChange = reason;
                }
            }
        }
    }
}
