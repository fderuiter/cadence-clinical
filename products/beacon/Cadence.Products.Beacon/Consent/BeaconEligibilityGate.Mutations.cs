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
        (BeaconParticipantIdentity identity, IReadOnlyList<BeaconParticipantEligibility> anchors) =
            await AcquireParticipantLockAsync(tenantKey, studyKey, participantKey, ct).ConfigureAwait(false);

        if (anchors.Count == 0)
        {
            _db.ParticipantEligibilities.Add(new BeaconParticipantEligibility
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantKey,
                StudyKey = studyKey,
                ParticipantKey = identity.CanonicalKey,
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

        foreach (BeaconParticipantEligibility anchor in anchors)
        {
            anchor.IsWithdrawn = true;
            anchor.WithdrawnAtUtc ??= now;
            anchor.WithdrawalReason = reason;
            anchor.ReasonForChange = reason;
            anchor.VersionIndex++;
        }

        await MarkActiveConsentRecordsWithdrawnAsync(identity, now, reason, ct).ConfigureAwait(false);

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
        (BeaconParticipantIdentity identity, IReadOnlyList<BeaconParticipantEligibility> anchors) =
            await AcquireParticipantLockAsync(tenantKey, studyKey, participantKey, ct).ConfigureAwait(false);

        if (anchors.Count == 0)
        {
            _db.ParticipantEligibilities.Add(new BeaconParticipantEligibility
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantKey,
                StudyKey = studyKey,
                ParticipantKey = identity.CanonicalKey,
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

        foreach (BeaconParticipantEligibility anchor in anchors)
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
}
