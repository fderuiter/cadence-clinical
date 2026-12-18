using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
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

/// <summary>
/// Evaluates participant consent disclosure eligibility strictly server-side against live
/// <see cref="IBeaconConsentService"/> and <see cref="BeaconDbContext"/> records so callers
/// cannot forge <see cref="ConsentDisclosureOutcome.Permitted"/> outcomes or bypass site scoping.
/// </summary>
public sealed class BeaconConsentDisclosureEvaluator(
    IBeaconConsentService consentService,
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

    private readonly IBeaconConsentService _consentService = consentService ?? throw new ArgumentNullException(nameof(consentService));
    private readonly BeaconDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly BeaconEligibilityGate _eligibilityGate = new(db ?? throw new ArgumentNullException(nameof(db)));

    /// <summary>
    /// Computes the deterministic consent disclosure decision and resolves the participant's
    /// authoritative site key from live durable Beacon state.
    /// </summary>
    /// <param name="tenantId">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Study identifier.</param>
    /// <param name="participantKey">Participant identifier.</param>
    /// <param name="requestedSiteKey">Optional caller-supplied site key to validate against authoritative state.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    public async Task<BeaconConsentDisclosureEvaluation> EvaluateAsync(
        ClinicalTenantId tenantId,
        Guid studyKey,
        Guid participantKey,
        Guid? requestedSiteKey,
        CancellationToken cancellationToken = default)
    {
        var clinicalStudy = new ClinicalStudyId(studyKey);
        var clinicalParticipant = new ClinicalParticipantId(participantKey);

        ParticipantEligibilityStatus eligibility = await _consentService
            .GetEligibilityStatusAsync(tenantId, clinicalStudy, clinicalParticipant, cancellationToken)
            .ConfigureAwait(false);

        List<BeaconConsentRecord> records = await _db.ConsentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId
                && r.StudyKey == clinicalStudy
                && r.ParticipantKey == clinicalParticipant)
            .ToListAsync(cancellationToken)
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

        Guid? effectiveSiteKey = authoritativeSiteKey
            ?? (requestedSiteKey is { } candidate && candidate != Guid.Empty ? candidate : null);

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
