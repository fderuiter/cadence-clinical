using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Execution.Application.Abstractions;
using Cadence.Apps.Execution.Domain.Ports;
using Cadence.Apps.Execution.Domain.Randomization;
using Cadence.Apps.Execution.Domain.Subjects;
using Cadence.Core.Domain;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

namespace Cadence.Apps.Execution.Application.Subjects;

/// <summary>
/// Direct typed implementation of <see cref="ISubjectApplicationService"/> (ADR-2428 §3.2, no MediatR),
/// per <c>02_technical_design.md</c> §3.1/§3.3. `MIG-SUBJ-018` implemented <see cref="CreateAsync"/> and
/// <see cref="RecordConsentAsync"/> — the two "creation-shaped" use cases (SCN-001/SCN-002). `MIG-SUBJ-019`
/// (this ticket) adds the remaining 5 interface members
/// (<see cref="AdvanceStateAsync"/>/<see cref="UpdateDemographicsAsync"/>/<see cref="DeleteDemographicsAsync"/>/
/// <see cref="GetDetailAsync"/>/<see cref="EvaluateAndTransitionScreeningAsync"/>) as a later, in-place
/// continuation of this same file (not a second physical file — this class is not declared <c>partial</c>,
/// since MIG-SUBJ-019's own Target Files entry is this exact path), covering 16 of the 25 raise sites and
/// SCN-003 through SCN-007.
///
/// <para>
/// <see cref="ResolveSubjectAsync"/> is the shared Rule 9 dual-lookup helper (try the surrogate id, then the
/// domain code) <see cref="RecordConsentAsync"/>, <see cref="AdvanceStateAsync"/>,
/// <see cref="UpdateDemographicsAsync"/>/<see cref="DeleteDemographicsAsync"/>, and <see cref="GetDetailAsync"/> all
/// use — kept as a private instance method (not duplicated per call site) so the two-step lookup sequencing lives in
/// exactly one place, per <c>02_technical_design.md</c> §3.2.
/// <see cref="EvaluateAndTransitionScreeningAsync"/> deliberately does <b>not</b> use it — see its own doc
/// comment for why a single, code-only lookup is the legacy-faithful choice there. Likewise,
/// <see cref="TransitionSubjectAsync"/> is the shared Rule 2 gate + transition + audit + response helper
/// <see cref="AdvanceStateAsync"/> and <see cref="EvaluateAndTransitionScreeningAsync"/> both call, so a
/// transition into <see cref="SubjectState.Enrolled"/> is gated, and audited on the blocked path, identically
/// through either entry point (SCN-005).
/// </para>
/// <para>
/// <paramref name="screeningEligibility"/> is <see cref="EvaluateAndTransitionScreeningAsync"/>'s injected
/// seam onto the out-of-slice eligibility rule engine (<c>01_spec.md</c>'s explicit boundary around
/// <c>apps/execution/eligibility_service.py</c>) — per this ticket's own text, "accept it as an injected
/// <c>Func&lt;...&gt;</c>/port for this ticket's purposes," since the rule engine itself does not exist in
/// this slice. Optional (defaulting to <see langword="null"/>) purely so this primary constructor's
/// pre-existing 7-argument call sites (MIG-SUBJ-018's own <c>SubjectApplicationServiceCreateTests</c>/
/// <c>SubjectApplicationServiceConsentTests</c>, which never exercise screening) keep compiling unmodified;
/// <see cref="EvaluateAndTransitionScreeningAsync"/> itself fails loudly (not a silently-guessed verdict) if
/// actually invoked without one configured.
/// </para>
/// Legacy Python source being replaced: <c>apps/execution/application/services.py</c>
/// (<c>SubjectLifecycleService.enroll_subject</c>, <c>.record_consent</c>, <c>.advance_subject_state</c>,
/// <c>.update_demographics</c>) and the business-logic portions of
/// <c>apps/execution/presentation/routers/subjects.py</c> (<c>get_subject_detail</c>,
/// <c>evaluate_and_transition_screening</c>, <c>update_subject_demographics_endpoint</c>,
/// <c>delete_subject_demographics_endpoint</c>, the RTSM-blinding filter).
/// @req:PRD-SUB-001
/// </summary>
public sealed partial class SubjectApplicationService(
    ISubjectRepository subjects,
    IConsentRepository consents,
    ISiteComplianceRepository compliance,
    IDemographicsEncryptionService demographicsEncryption,
    IAuditLogWriter auditLog,
    ICurrentAuditContextAccessor auditContext,
    Func<ClinicalSubject, CancellationToken, Task<bool>>? screeningEligibility = null,
    IClock? clock = null,
    IKernelEnrollmentSynchronizer? kernelEnrollmentSynchronizer = null) : ISubjectApplicationService
{
    private readonly IClock _clock = clock ?? SystemClock.Instance;

    // ---- MIG-SUBJ-018: CreateAsync & RecordConsentAsync ----------------------------------------

    /// <summary>
    /// Enrolls a new <see cref="ClinicalSubject"/> (SCN-001): assigns the next sequential
    /// <c>enrollment_index</c> via the shared, transaction-scoped, advisory-locked
    /// <see cref="ISubjectRepository.EnrollNextIndexAsync"/> (MIG-SUBJ-013) rather than a second
    /// index-assignment query, encrypts a supplied <see cref="DemographicsPayload"/> before it ever
    /// reaches the aggregate, writes an <c>ENROLL_SUBJECT</c> audit entry, and returns
    /// <see cref="SubjectResponse.FromAggregate"/>. <see cref="SubjectCreateRequest.SiteId"/>
    /// is passed to <see cref="SiteCode"/>'s constructor unconditionally whenever it is non-null (never
    /// pre-filtered on length): per <see cref="SubjectCreateRequest"/>'s own doc comment, an explicitly-empty
    /// site id is valid at the DTO's own shape rules and the empty-string-as-absent ambiguity is deliberately
    /// resolved downstream by <see cref="SiteCode"/>'s constructor throwing, not silently treated as "no site"
    /// here.
    /// </summary>
    public async Task<Result<SubjectResponse>> CreateAsync(SubjectCreateRequest request, CancellationToken ct)
    {
        string? encryptedDemographics = request.Demographics is { } demographics
            ? demographicsEncryption.Encrypt(ToDictionary(demographics))
            : null;

        var subjectCode = new SubjectCode(request.SubjectId);
        var studyCode = new StudyCode(request.StudyId);
        SiteCode? siteCode = request.SiteId is not null ? new SiteCode(request.SiteId) : null;
        var subjectId = SubjectId.New();
        Guid? kernelEnrollmentId = null;

        if (kernelEnrollmentSynchronizer is not null
            && siteCode is { } assignedSite
            && await subjects.GetByCodeAsync(subjectCode.Value, ct).ConfigureAwait(false) is null)
        {
            var syncResult = await kernelEnrollmentSynchronizer.SynchronizeScreeningEnrollmentAsync(
                subjectId.Value,
                studyCode.Value,
                assignedSite.Value,
                subjectCode.Value,
                _clock.UtcNow,
                auditContext.ChangeReason,
                ct).ConfigureAwait(false);
            if (syncResult.IsFailure)
            {
                return Result<SubjectResponse>.Failure(syncResult.Error!);
            }

            if (syncResult.Value != Guid.Empty)
            {
                kernelEnrollmentId = syncResult.Value;
            }
        }

        // The index read, the insert and its audit entry are one unit of work under the per-study lock; a transient
        // failure re-runs all three (#5383).
        var enrolled = await subjects.ExecuteInTransactionAsync(async token =>
        {
            int enrollmentIndex = await subjects.EnrollNextIndexAsync(studyCode, token).ConfigureAwait(false);

            var subject = ClinicalSubject.Create(subjectCode, studyCode, siteCode, enrollmentIndex,
                encryptedDemographics, stratFactors: null, id: subjectId, kernelEnrollmentId: kernelEnrollmentId);
            // MIG-SUBJ-017: the .NET replacement for the legacy's own `current_change_reason.get() or "..."`
            // per-endpoint idiom is this one, uniformly-defaulting accessor — see ICurrentAuditContextAccessor's
            // own doc comment ("closing the legacy's two-idiom split... giving every reader exactly one
            // resolution path"). This deliberately does not reproduce the router's distinct literal fallback
            // text ("Initial Subject Creation"); MIG-SUBJ-017 already unified every such fallback onto one
            // constant (fail-closed X-Change-Reason).
            subject.ReasonForChange = auditContext.ChangeReason;

            await subjects.AddAsync(subject, token).ConfigureAwait(false);
            await auditLog.WriteAsync(nameof(ClinicalSubject), subject.Id.ToString(), "ENROLL_SUBJECT",
                auditContext.UserId, subject.ReasonForChange, oldValues: null, newValues: null, token).ConfigureAwait(false);
            await subjects.SaveChangesAsync(token).ConfigureAwait(false);
            return subject;
        }, ct).ConfigureAwait(false);

        return SubjectResponse.FromAggregate(enrolled);
    }

    /// <summary>
    /// Records or merges a <see cref="SubjectConsent"/> (SCN-002). Resolves the subject via the shared
    /// <see cref="ResolveSubjectAsync"/> dual-lookup; looks up an existing consent row for the exact
    /// <c>(subjectCode, studyCode, versionIndex)</c> triple and, if found, delegates to
    /// <see cref="SubjectConsent.MergeResubmission"/> (MIG-SUBJ-005's field-merge semantics) rather than
    /// creating a duplicate row. When the incoming consent no longer requires reconsent and was actually
    /// signed (<c>IcfSigned</c>) or paper-overridden, every <i>other</i> consent row for the same subject
    /// still requiring reconsent is cleared in the same unit of work (Rule 3's cascade, SCN-002).
    /// </summary>
    public async Task<Result<SubjectConsentResponse>> RecordConsentAsync(
        string subjectIdOrCode, SubjectConsentRequest request, CancellationToken ct)
    {
        var subject = await ResolveSubjectAsync(subjectIdOrCode, ct).ConfigureAwait(false);
        if (subject is null)
        {
            return SubjectErrors.NotFound(subjectIdOrCode);
        }

        var studyCode = new StudyCode(request.ProtocolVersion.StudyId);
        int versionIndex = request.ProtocolVersion.VersionIndex;

        var existing = await consents.GetAsync(subject.SubjectCode, studyCode, versionIndex, ct).ConfigureAwait(false);

        // A signed consent needs the date it was signed: from this request, or already on file for this
        // consent version. It is never defaulted to the current time (#4824).
        if (request.IcfSigned && (request.IcfSignedDate ?? existing?.IcfSignedDate) is null)
        {
            return SubjectErrors.SignedConsentDateRequired();
        }

        SubjectConsent consent;
        if (existing is not null)
        {
            // Rule 9 field-merge-on-resubmission (MIG-SUBJ-005) — never a full overwrite.
            // `incomingProtocolVersion` stays null: SubjectConsentRequest carries no wire field distinct
            // from ProtocolVersion.VersionTag (already passed as `versionTag` below) that could supply it.
            existing.MergeResubmission(request.ProtocolVersion.VersionTag, request.IcfSigned, request.IcfSignedDate,
                request.RequiresReconsent, request.IsPaperOverride, incomingProtocolVersion: null);
            consent = existing;
        }
        else
        {
            var version = new ProtocolVersionRef(studyCode, request.ProtocolVersion.VersionTag, versionIndex);
            consent = SubjectConsent.Create(subject.SubjectCode, version, request.IcfSigned, request.IcfSignedDate,
                request.RequiresReconsent, request.IsPaperOverride);
            await consents.AddAsync(consent, ct).ConfigureAwait(false);
        }

        consent.ReasonForChange = auditContext.ChangeReason;

        if (!request.RequiresReconsent && (request.IcfSigned || request.IsPaperOverride))
        {
            var others = await consents.GetOtherRequiringReconsentAsync(subject.SubjectCode, studyCode, versionIndex, ct)
                .ConfigureAwait(false);
            foreach (var other in others)
            {
                other.ClearReconsentRequirement();
            }
        }

        await auditLog.WriteAsync(nameof(SubjectConsent), consent.Id.ToString(), "RECORD_CONSENT",
            auditContext.UserId, consent.ReasonForChange, oldValues: null, newValues: null, ct).ConfigureAwait(false);
        await consents.SaveChangesAsync(ct).ConfigureAwait(false);

        return new SubjectConsentResponse(consent.Id, consent.SubjectCode, consent.ProtocolVersion.StudyCode,
            consent.ProtocolVersion.VersionTag, consent.ProtocolVersion.VersionIndex, consent.IcfSigned,
            consent.IcfSignedDate, consent.RequiresReconsent, consent.IsPaperOverride, consent.VersionIndex);
    }

    // ---- MIG-SUBJ-019: AdvanceState/UpdateDemographics/Delete/Detail/Screening -------------------------

    /// <summary>
    /// Assigns a clinical site to a siteless <see cref="ClinicalSubject"/>, synchronizes screening enrollment with the
    /// kernel via <see cref="IKernelEnrollmentSynchronizer.SynchronizeScreeningEnrollmentAsync"/>, and writes an
    /// <c>ASSIGN_SITE</c> audit entry recording the previous and newly assigned <c>site_id</c>.
    /// </summary>
    public async Task<Result<SubjectResponse>> AssignSiteAsync(
        string subjectIdOrCode, SubjectSiteAssignmentRequest request, string changeReason, CancellationToken ct)
    {
        var subject = await ResolveSubjectAsync(subjectIdOrCode, ct).ConfigureAwait(false);
        if (subject is null)
        {
            return SubjectErrors.NotFound(subjectIdOrCode);
        }

        if (string.IsNullOrWhiteSpace(request.SiteCode))
        {
            return DomainError.Validation("SITE_ID_REQUIRED", "site_id is required.");
        }

        SiteCode siteCode;
        try
        {
            siteCode = new SiteCode(request.SiteCode.Trim());
        }
        catch (ArgumentException ex)
        {
            return DomainError.Validation("INVALID_SITE_CODE", ex.Message);
        }

        string? previousSiteId = subject.SiteCode?.Value;
        var assignResult = subject.AssignSite(siteCode);
        if (assignResult.IsFailure)
        {
            return Result<SubjectResponse>.Failure(assignResult.Error!);
        }

        if (kernelEnrollmentSynchronizer is not null)
        {
            var syncResult = await kernelEnrollmentSynchronizer.SynchronizeScreeningEnrollmentAsync(
                subject.Id.Value,
                subject.StudyCode.Value,
                siteCode.Value,
                subject.SubjectCode.Value,
                _clock.UtcNow,
                changeReason,
                ct).ConfigureAwait(false);
            if (syncResult.IsFailure)
            {
                return Result<SubjectResponse>.Failure(syncResult.Error!);
            }

            if (syncResult.Value != Guid.Empty)
            {
                subject.BindKernelEnrollment(syncResult.Value);
            }
        }

        subject.ReasonForChange = changeReason;
        await auditLog.WriteAsync(
            nameof(ClinicalSubject),
            subject.Id.ToString(),
            "ASSIGN_SITE",
            auditContext.UserId,
            changeReason,
            oldValues: new Dictionary<string, object?> { ["site_id"] = previousSiteId },
            newValues: new Dictionary<string, object?> { ["site_id"] = siteCode.Value },
            ct).ConfigureAwait(false);
        await subjects.SaveChangesAsync(ct).ConfigureAwait(false);

        return SubjectResponse.FromAggregate(subject);
    }

    /// <summary>
    /// Transitions a subject's lifecycle state (SCN-003/SCN-005), folding legacy raise sites #1/#4-#6/#14-#19.
    /// Resolves the subject via the shared <see cref="ResolveSubjectAsync"/> dual-lookup; an unparseable
    /// <see cref="SubjectStateUpdateRequest.Target"/> maps to the same <c>INVALID_STATE_TRANSITION</c> code a
    /// well-formed-but-forbidden transition would (closing raise site #6 onto #4/#5's family, per Rule 9 —
    /// callers cannot distinguish a typo'd state name from a legal-but-forbidden one from the response alone).
    /// The Rule 2 site-compliance gate, the actual transition, the audit write, and the response
    /// (built from the aggregate, D8) are then all delegated to <see cref="TransitionSubjectAsync"/> — see that method's own doc
    /// comment for why it is shared with <see cref="EvaluateAndTransitionScreeningAsync"/>.
    /// </summary>
    public async Task<Result<SubjectResponse>> AdvanceStateAsync(
        string subjectIdOrCode, SubjectStateUpdateRequest request, string changeReason, CancellationToken ct)
    {
        var subject = await ResolveSubjectAsync(subjectIdOrCode, ct).ConfigureAwait(false);
        if (subject is null)
        {
            return SubjectErrors.NotFound(subjectIdOrCode);
        }

        if (!SubjectStateCodec.TryParse(request.Target, out var target))
        {
            return SubjectErrors.InvalidStateTransition(SubjectStateCodec.ToCode(subject.Status), request.Target ?? "");
        }

        return await TransitionSubjectAsync(subject, target, changeReason, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Re-encrypts demographics and/or replaces stratification factors (SCN-004 failure path/SCN-006 success
    /// path), subject to <see cref="ClinicalSubject"/>'s post-randomization lock. Dual-lookup uniformly
    /// (closing raise site #2: the legacy router's own inline lookup bypassed
    /// <c>SubjectLifecycleService.update_demographics</c>'s dual-lookup entirely — this port uses the
    /// service-layer dual-lookup for every call site instead, a deliberate, documented closing of that gap).
    /// Strat factors are checked before demographics, mirroring the legacy router's own check ordering
    /// (<c>subjects.py:690-692</c> then <c>:705-707</c>, raise sites #21 then #23) — a strat-factors failure
    /// short-circuits before any demographics re-encryption is attempted, and neither mutation is persisted
    /// (no <c>SaveChangesAsync</c> has run yet) if either fails.
    /// </summary>
    public async Task<Result<SubjectResponse>> UpdateDemographicsAsync(
        string subjectIdOrCode, SubjectDemographicsUpdateRequest request, string changeReason, CancellationToken ct)
    {
        var subject = await ResolveSubjectAsync(subjectIdOrCode, ct).ConfigureAwait(false);
        if (subject is null)
        {
            return SubjectErrors.NotFound(subjectIdOrCode);
        }

        if (request.StratFactors is { } stratFactors)
        {
            var stratResult = subject.UpdateStratFactors(stratFactors);
            if (stratResult.IsFailure)
            {
                // `!`: Result<T>.Error is non-null exactly when IsFailure is true (Result<T>'s own
                // constructor invariant, packages/engine_core/src/Result.cs) -- re-wrapped into
                // Result<SubjectResponse> since stratResult's TValue (bool) differs from this method's.
                return Result<SubjectResponse>.Failure(stratResult.Error!);
            }
        }

        if (request.Demographics is { } demographics)
        {
            // Raise site #22's fix. The legacy lock check decrypts the *existing* stored ciphertext to
            // compare "did this update actually change demographics" and, on a decrypt failure, silently
            // treats it as current_demo={} -- which can spuriously look like a change and misreport
            // LOCKED_FACTOR_MUTATION for a subject whose demographics were never actually mutated, merely
            // corrupted-at-rest. ClinicalSubject.UpdateDemographics (MIG-SUBJ-004) already collapses raise
            // sites #3/#21/#23 onto one unconditional post-randomization guard (02_technical_design.md
            // §2.3/§4.1), so the decrypted value itself is never consulted for a verdict here -- it is
            // decrypted, and the result deliberately discarded, purely so a corrupted existing ciphertext
            // fails loudly before that unconditional guard would otherwise mask the real problem behind
            // LOCKED_FACTOR_MUTATION.
            if (subject.IsPostRandomization() && subject.EncryptedDemographics is { } existingCiphertext)
            {
                _ = demographicsEncryption.Decrypt(existingCiphertext);
            }

            string newEncryptedDemographics = demographicsEncryption.Encrypt(ToDictionary(demographics));
            var demographicsResult = subject.UpdateDemographics(newEncryptedDemographics);
            if (demographicsResult.IsFailure)
            {
                // `!`: same Result<T>.Error non-null-when-IsFailure invariant as above.
                return Result<SubjectResponse>.Failure(demographicsResult.Error!);
            }
        }

        subject.ReasonForChange = changeReason;
        // Unlike the legacy router (which bypassed SubjectLifecycleService.update_demographics entirely for
        // every HTTP call -- raise site #2), this port always routes through the one method above, so a
        // strat-factors-only update now also gets an UPDATE_DEMOGRAPHICS audit entry the legacy *router*
        // path never wrote for that case (only the legacy *service* method -- exercised solely by SCN-006's
        // direct unit test -- ever audited this action; fixtures/output_expected_nominal.json's SCN-004-A,
        // which replays the router's own strat-factors-only path, has no audit_assertions for exactly this
        // reason). This is the same kind of deliberate, documented consolidation as the dual-lookup fix
        // above, not a hidden behavior change.
        await auditLog.WriteAsync(nameof(ClinicalSubject), subject.Id.ToString(), "UPDATE_DEMOGRAPHICS",
            auditContext.UserId, changeReason, oldValues: null, newValues: null, ct).ConfigureAwait(false);
        await subjects.SaveChangesAsync(ct).ConfigureAwait(false);

        return SubjectResponse.FromAggregate(subject);
    }

    /// <summary>
    /// Soft-deletes (clears) demographics (raise site #25) — a distinct error family
    /// (<see cref="SubjectErrors.SoftDeleteBlocked"/>) from <see cref="UpdateDemographicsAsync"/>'s
    /// <see cref="SubjectErrors.LockedFactorMutation"/> despite both gating on the same
    /// <see cref="ClinicalSubject.IsPostRandomization"/> predicate. Writes a <c>DELETE_DEMOGRAPHICS</c> audit
    /// entry in the same transaction (#4767; the legacy endpoint wrote none).
    /// </summary>
    public async Task<Result<SubjectResponse>> DeleteDemographicsAsync(
        string subjectIdOrCode, string changeReason, CancellationToken ct)
    {
        var subject = await ResolveSubjectAsync(subjectIdOrCode, ct).ConfigureAwait(false);
        if (subject is null)
        {
            return SubjectErrors.NotFound(subjectIdOrCode);
        }

        var clearResult = subject.ClearDemographics();
        if (clearResult.IsFailure)
        {
            // `!`: same Result<T>.Error non-null-when-IsFailure invariant as UpdateDemographicsAsync above.
            return Result<SubjectResponse>.Failure(clearResult.Error!);
        }

        subject.ReasonForChange = changeReason;
        await auditLog.WriteAsync(nameof(ClinicalSubject), subject.Id.ToString(), "DELETE_DEMOGRAPHICS",
            auditContext.UserId, changeReason, oldValues: null, newValues: null, ct).ConfigureAwait(false);
        await subjects.SaveChangesAsync(ct).ConfigureAwait(false);

        return SubjectResponse.FromAggregate(subject);
    }
}
