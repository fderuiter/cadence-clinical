using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Audit;

/// <summary>
/// Server-evaluated consent disclosure outcome computed from live durable Beacon consent,
/// withdrawal, re-consent, and eligibility state (CORE-FEAT-785, CORE-AMB-731).
/// </summary>
/// <param name="Outcome">Deterministic server-computed disclosure outcome.</param>
/// <param name="DenialCode">Canonical denial code when <paramref name="Outcome"/> is <see cref="ConsentDisclosureOutcome.Denied"/>; otherwise null.</param>
/// <param name="ConsentDirectiveId">Server-resolved active or latest consent directive identifier, when available.</param>
/// <param name="AuthoritativeSiteKey">Participant's authoritative site resolved from durable consent or subject records.</param>
/// <param name="EffectiveSiteKey">Resolved site key for scoping and audit attribution.</param>
/// <param name="HasSiteConflict">True when a caller-supplied site key conflicts with the participant's authoritative site.</param>
public sealed record BeaconConsentDisclosureEvaluation(
    ConsentDisclosureOutcome Outcome,
    string? DenialCode,
    string? ConsentDirectiveId,
    Guid? AuthoritativeSiteKey,
    Guid? EffectiveSiteKey,
    bool HasSiteConflict);

/// <summary>An evaluated disclosure decision and its durable audit record.</summary>
/// <param name="Evaluation">Outcome computed from consent state under the participant lock.</param>
/// <param name="Record">Recorded decision; null when the caller may not act on the participant's site, so nothing was recorded.</param>
public sealed record BeaconConsentDisclosureDecision(
    BeaconConsentDisclosureEvaluation Evaluation,
    ConsentDisclosureAuditRecord? Record);

/// <summary>
/// Evaluates participant consent disclosure eligibility strictly server-side against live
/// <see cref="BeaconDbContext"/> records so callers cannot forge <see cref="ConsentDisclosureOutcome.Permitted"/>
/// outcomes or bypass site scoping.
/// </summary>
public sealed class BeaconConsentDisclosureEvaluator(
    IConsentDisclosureAuditService auditService,
    BeaconDbContext db)
{
    /// <summary>Canonical denial code when participant consent has been withdrawn.</summary>
    public const string ConsentWithdrawnCode = "BEACON.CONSENT_WITHDRAWN";

    /// <summary>Canonical denial code when participant eligibility has been revoked.</summary>
    public const string ParticipantIneligibleCode = "BEACON.PARTICIPANT_INELIGIBLE";

    /// <summary>Canonical denial code when pending protocol amendment re-consent exists.</summary>
    public const string ReconsentRequiredCode = "BEACON.RECONSENT_REQUIRED";

    /// <summary>Canonical denial code when no active signed consent record exists.</summary>
    public const string NoActiveConsentCode = "BEACON.NO_ACTIVE_CONSENT";

    private readonly IConsentDisclosureAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly BeaconDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly BeaconEligibilityGate _eligibilityGate = new(db ?? throw new ArgumentNullException(nameof(db)));

    /// <summary>
    /// Evaluates a disclosure and records the decision in one transaction that holds the participant lock. A withdrawal,
    /// revocation or re-consent requirement therefore commits either before the evaluation, which then denies, or after
    /// the decision is recorded. It can't land between the two.
    /// </summary>
    /// <param name="request">Disclosure inputs. Its site, outcome, directive and denial code are replaced by the evaluated ones.</param>
    /// <param name="requestedSiteKey">Optional caller-supplied site key to validate against authoritative state.</param>
    /// <param name="mayRecord">Decides from the evaluated site whether the caller may record a decision for this participant.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    public async Task<BeaconConsentDisclosureDecision> EvaluateAndRecordAsync(
        ConsentDisclosureEvaluationRequest request,
        Guid? requestedSiteKey,
        Func<BeaconConsentDisclosureEvaluation, bool> mayRecord,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(mayRecord);

        // Hosts without a relational database keep Core's in-memory service, which has no transaction to join.
        var stagedAudit = _auditService as IStagedConsentDisclosureAuditService;
        if (stagedAudit is null && _db.Database.IsRelational())
        {
            throw new InvalidOperationException(
                $"'{_auditService.GetType().Name}' can't record a disclosure in the transaction that evaluated it. "
                + $"Register an {nameof(IStagedConsentDisclosureAuditService)}.");
        }

        return await _db.ExecuteGxPProductWriteAsync(
            async ct =>
            {
                BeaconConsentDisclosureEvaluation evaluation = await EvaluateUnderLockAsync(
                    request.TenantId, request.StudyKey, request.ParticipantKey, requestedSiteKey, ct).ConfigureAwait(false);
                if (!mayRecord(evaluation))
                {
                    return new BeaconConsentDisclosureDecision(evaluation, Record: null);
                }

                ConsentDisclosureEvaluationRequest evaluated = request with
                {
                    SiteKey = evaluation.EffectiveSiteKey,
                    Outcome = evaluation.Outcome,
                    PolicyContext = request.PolicyContext with
                    {
                        ConsentDirectiveId = evaluation.ConsentDirectiveId,
                        DenialCode = evaluation.DenialCode,
                    },
                };

                ConsentDisclosureAuditRecord record = stagedAudit is not null
                    ? await stagedAudit.StageDecisionAsync(_db, evaluated, ct).ConfigureAwait(false)
                    : await _auditService.RecordDecisionAsync(evaluated, ct).ConfigureAwait(false);
                return new BeaconConsentDisclosureDecision(evaluation, record);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<BeaconConsentDisclosureEvaluation> EvaluateUnderLockAsync(
        ClinicalTenantId tenantId,
        Guid studyKey,
        Guid participantKey,
        Guid? requestedSiteKey,
        CancellationToken cancellationToken)
    {
        var clinicalStudy = new ClinicalStudyId(studyKey);
        var clinicalParticipant = new ClinicalParticipantId(participantKey);

        ParticipantEligibilityStatus eligibility = await _eligibilityGate
            .EvaluateEligibilityAsync(tenantId, clinicalStudy, clinicalParticipant, acquireLock: true, cancellationToken)
            .ConfigureAwait(false);

        BeaconParticipantIdentity identity = await _eligibilityGate
            .ResolveIdentityAsync(tenantId, clinicalStudy, clinicalParticipant, cancellationToken)
            .ConfigureAwait(false);
        List<BeaconConsentRecord> records = await _eligibilityGate
            .LoadConsentRecordsAsync(identity, cancellationToken)
            .ConfigureAwait(false);

        BeaconConsentRecord? latestActive = records
            .Where(static r => string.Equals(r.Status, "Active", StringComparison.Ordinal))
            .OrderByDescending(static r => r.SignedAtUtc)
            .ThenByDescending(static r => r.Id)
            .FirstOrDefault();

        BeaconConsentRecord? latestAny = records
            .OrderByDescending(static r => r.SignedAtUtc)
            .ThenByDescending(static r => r.Id)
            .FirstOrDefault();

        Guid? authoritativeSiteKey = ResolveAuthoritativeSiteFromRecords(latestActive, latestAny);
        if (authoritativeSiteKey is null)
        {
            ClinicalSiteId? enrolledSite = await _eligibilityGate
                .ResolveEnrolledSiteAsync(tenantId, clinicalStudy, clinicalParticipant, cancellationToken)
                .ConfigureAwait(false);
            if (enrolledSite is { IsEmpty: false } site)
            {
                authoritativeSiteKey = site.Value;
            }
        }

        bool hasSiteConflict = requestedSiteKey is { } reqSite
            && reqSite != Guid.Empty
            && authoritativeSiteKey is { } authSite
            && reqSite != authSite;

        Guid? effectiveSiteKey = authoritativeSiteKey;

        if (eligibility.IsWithdrawn)
        {
            return new BeaconConsentDisclosureEvaluation(
                ConsentDisclosureOutcome.Denied,
                ConsentWithdrawnCode,
                latestAny?.Id.ToString("D"),
                authoritativeSiteKey,
                effectiveSiteKey,
                hasSiteConflict);
        }

        if (!eligibility.IsEligible)
        {
            return new BeaconConsentDisclosureEvaluation(
                ConsentDisclosureOutcome.Denied,
                ParticipantIneligibleCode,
                latestAny?.Id.ToString("D"),
                authoritativeSiteKey,
                effectiveSiteKey,
                hasSiteConflict);
        }

        if (eligibility.PendingReconsentRevisions.Count > 0)
        {
            return new BeaconConsentDisclosureEvaluation(
                ConsentDisclosureOutcome.Denied,
                ReconsentRequiredCode,
                (latestActive ?? latestAny)?.Id.ToString("D"),
                authoritativeSiteKey,
                effectiveSiteKey,
                hasSiteConflict);
        }

        if (!eligibility.HasActiveConsent || latestActive is null)
        {
            return new BeaconConsentDisclosureEvaluation(
                ConsentDisclosureOutcome.Denied,
                NoActiveConsentCode,
                null,
                authoritativeSiteKey,
                effectiveSiteKey,
                hasSiteConflict);
        }

        return new BeaconConsentDisclosureEvaluation(
            ConsentDisclosureOutcome.Permitted,
            DenialCode: null,
            ConsentDirectiveId: latestActive.Id.ToString("D"),
            AuthoritativeSiteKey: authoritativeSiteKey,
            EffectiveSiteKey: effectiveSiteKey,
            HasSiteConflict: hasSiteConflict);
    }

    private static Guid? ResolveAuthoritativeSiteFromRecords(
        BeaconConsentRecord? latestActive,
        BeaconConsentRecord? latestAny)
    {
        if (latestActive is not null && !latestActive.SiteKey.IsEmpty)
        {
            return latestActive.SiteKey.Value;
        }

        if (latestAny is not null && !latestAny.SiteKey.IsEmpty)
        {
            return latestAny.SiteKey.Value;
        }

        return null;
    }
}
