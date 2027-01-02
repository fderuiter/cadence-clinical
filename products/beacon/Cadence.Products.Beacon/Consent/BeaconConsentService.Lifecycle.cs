using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;

namespace Cadence.Products.Beacon.Consent;

public sealed partial class BeaconConsentService
{
    public async Task RequireReconsentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string templateCode,
        string requiredRevision,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateAuthenticatedActor(caller);
        await _siteScopeGuard.EnsureStaffCanAccessParticipantAsync(caller, tenantKey, studyKey, participantKey, cancellationToken).ConfigureAwait(false);
        ArgumentException.ThrowIfNullOrWhiteSpace(templateCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredRevision);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        DateTimeOffset now = _clock.UtcNow;
        string trimmedTemplate = templateCode.Trim();
        string trimmedRevision = requiredRevision.Trim();
        string trimmedReason = reason.Trim();

        await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            BeaconParticipantIdentity participant = await _gate.ResolveIdentityAsync(tenantKey, studyKey, participantKey, ct).ConfigureAwait(false);
            Guid requirementId = await _gate
                .RequireReconsentAsync(participant, trimmedTemplate, trimmedRevision, caller.ActorId, trimmedReason, now, ct)
                .ConfigureAwait(false);

            return await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
                tenantKey,
                caller.ActorId,
                "REQUIRE_RECONSENT",
                "BeaconReconsentRequirement",
                requirementId.ToString("D"),
                trimmedReason,
                JsonSerializer.Serialize(new
                {
                    participant_key = participantKey.Value,
                    template_code = trimmedTemplate,
                    required_revision = trimmedRevision,
                }),
                now), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ParticipantEligibilityStatus> WithdrawConsentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string reason,
        CancellationToken cancellationToken = default,
        string? verifiedSigTokenId = null)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateAuthenticatedActor(caller);
        BeaconStudyScopeGuard.EnsureParticipantAuthorizedForStudy(caller, tenantKey, studyKey, participantKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        DateTimeOffset now = _clock.UtcNow;
        string trimmedReason = reason.Trim();
        string? normalizedSigTokenId = string.IsNullOrWhiteSpace(verifiedSigTokenId) ? null : verifiedSigTokenId.Trim();

        await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            await _gate.RecordWithdrawalAsync(tenantKey, studyKey, participantKey, caller.ActorId, trimmedReason, now, ct)
                .ConfigureAwait(false);

            return await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
                tenantKey,
                caller.ActorId,
                "WITHDRAW_CONSENT",
                "BeaconConsentRecord",
                participantKey.ToString(),
                trimmedReason,
                JsonSerializer.Serialize(new
                {
                    participant_key = participantKey.Value,
                    withdrawn_at_utc = now,
                    sig_token_id = normalizedSigTokenId,
                }),
                now), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        return await GetEligibilityStatusAsync(tenantKey, studyKey, participantKey, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ParticipantEligibilityStatus> RevokeEligibilityAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateAuthenticatedActor(caller);
        await _siteScopeGuard.EnsureStaffCanAccessParticipantAsync(caller, tenantKey, studyKey, participantKey, cancellationToken).ConfigureAwait(false);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        DateTimeOffset now = _clock.UtcNow;
        string trimmedReason = reason.Trim();

        await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            await _gate.RevokeEligibilityAsync(tenantKey, studyKey, participantKey, caller.ActorId, trimmedReason, now, ct)
                .ConfigureAwait(false);

            return await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
                tenantKey,
                caller.ActorId,
                "REVOKE_ELIGIBILITY",
                "BeaconParticipantEligibility",
                participantKey.ToString(),
                trimmedReason,
                JsonSerializer.Serialize(new
                {
                    participant_key = participantKey.Value,
                    revoked_at_utc = now,
                }),
                now), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        return await GetEligibilityStatusAsync(tenantKey, studyKey, participantKey, cancellationToken).ConfigureAwait(false);
    }

    public Task<ParticipantEligibilityStatus> GetEligibilityStatusAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default) =>
        _gate.EvaluateEligibilityAsync(tenantKey, studyKey, participantKey, acquireLock: false, cancellationToken);
}
