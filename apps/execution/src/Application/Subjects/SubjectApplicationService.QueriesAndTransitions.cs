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

public sealed partial class SubjectApplicationService
{
    /// <summary>
    /// Full subject detail (raise site #13), resolved via the shared <see cref="ResolveSubjectAsync"/> dual-lookup
    /// (surrogate UUID PK first, then domain subject code) so addressable Clinical Canvas participant links
    /// (<c>participant:&lt;uuid&gt;</c>) and legacy subject-code routes both resolve cleanly. The treatment group,
    /// randomisation seed and investigational product id are always null here: the arm lives only encrypted on the
    /// randomisation allocation, and the endpoint asks <c>RandomizationApplicationService.RevealAsync</c> for it only
    /// when the caller is unblinded (#5607).
    /// </summary>
    public async Task<Result<SubjectDetailResponse>> GetDetailAsync(string subjectId, CancellationToken ct)
    {
        var subject = await ResolveSubjectAsync(subjectId, ct).ConfigureAwait(false);
        if (subject is null)
        {
            return SubjectErrors.NotFound(subjectId);
        }

        return new SubjectDetailResponse(
            subject.Id,
            subject.SubjectCode,
            subject.StudyCode,
            SubjectStateCodec.ToCode(subject.Status),
            subject.SiteCode,
            subject.ActiveProtocolVersion,
            subject.EnrollmentIndex,
            TreatmentGroup: null,
            RandomizationSeed: null,
            InvestigationalProductId: null,
            EnrollmentRef: subject.EnrollmentRef);
    }

    /// <summary>Default page size for <see cref="ListAsync"/>.</summary>
    public const int DefaultListLimit = 50;

    /// <summary>Largest page <see cref="ListAsync"/> returns, whatever the caller asks for.</summary>
    public const int MaxListLimit = 200;

    /// <summary>
    /// Lists one page of a study's subjects in enrollment order. A missing study, a malformed study or site
    /// code, an unknown status, a limit outside 1..<see cref="MaxListLimit"/> or a negative offset is a
    /// validation error rather than a silently widened or emptied list.
    /// </summary>
    public async Task<Result<SubjectListResponse>> ListAsync(string? studyId, string? siteId, string? status, int? limit,
        int? offset, CancellationToken ct, IReadOnlyCollection<string>? allowedSiteIds = null, string? query = null)
    {
        if (string.IsNullOrWhiteSpace(studyId))
        {
            return DomainError.Validation("STUDY_ID_REQUIRED", "study_id is required to list subjects.");
        }

        StudyCode studyCode;
        try
        {
            studyCode = new StudyCode(studyId);
        }
        catch (ArgumentException ex)
        {
            return DomainError.Validation("INVALID_STUDY_CODE", ex.Message);
        }

        SiteCode? siteCode = null;
        if (!string.IsNullOrWhiteSpace(siteId))
        {
            try
            {
                siteCode = new SiteCode(siteId);
            }
            catch (ArgumentException ex)
            {
                return DomainError.Validation("INVALID_SITE_CODE", ex.Message);
            }
        }

        IReadOnlyCollection<SiteCode>? allowedSites = null;
        if (siteCode is null && allowedSiteIds is not null)
        {
            allowedSites = allowedSiteIds
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => new SiteCode(s.Trim()))
                .ToList();
        }

        SubjectState? state = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!SubjectStateCodec.TryParse(status, out var parsed))
            {
                return DomainError.Validation("INVALID_SUBJECT_STATUS", $"'{status}' is not a subject status.");
            }

            state = parsed;
        }

        int pageSize = limit ?? DefaultListLimit;
        if (pageSize is < 1 or > MaxListLimit)
        {
            return DomainError.Validation("INVALID_LIMIT", $"limit must be between 1 and {MaxListLimit}.");
        }

        int skip = offset ?? 0;
        if (skip < 0)
        {
            return DomainError.Validation("INVALID_OFFSET", "offset cannot be negative.");
        }

        string? trimmedQuery = string.IsNullOrWhiteSpace(query) ? null : query.Trim();

        var page = await subjects.ListAsync(
                new SubjectListCriteria(studyCode, siteCode, state, pageSize, skip, allowedSites, trimmedQuery), ct)
            .ConfigureAwait(false);

        return new SubjectListResponse(page.Items.Select(SubjectSummaryResponse.FromAggregate).ToList(), page.Total,
            pageSize, skip);
    }

    /// <inheritdoc />
    public async Task<Result<SubjectCountsResponse>> GetCountsAsync(
        string? studyId,
        string? siteId,
        CancellationToken ct,
        IReadOnlyCollection<string>? allowedSiteIds = null)
    {
        if (string.IsNullOrWhiteSpace(studyId))
        {
            return DomainError.Validation("STUDY_ID_REQUIRED", "study_id is required to count subjects.");
        }

        StudyCode studyCode;
        try
        {
            studyCode = new StudyCode(studyId);
        }
        catch (ArgumentException ex)
        {
            return DomainError.Validation("INVALID_STUDY_CODE", ex.Message);
        }

        SiteCode? siteCode = null;
        if (!string.IsNullOrWhiteSpace(siteId))
        {
            try
            {
                siteCode = new SiteCode(siteId);
            }
            catch (ArgumentException ex)
            {
                return DomainError.Validation("INVALID_SITE_CODE", ex.Message);
            }
        }

        IReadOnlyCollection<SiteCode>? allowedSites = null;
        if (siteCode is null && allowedSiteIds is not null)
        {
            allowedSites = allowedSiteIds
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => new SiteCode(s.Trim()))
                .ToList();
        }

        var grouped = await subjects
            .CountByStatusAsync(new SubjectCountCriteria(studyCode, siteCode, allowedSites), ct)
            .ConfigureAwait(false);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        int total = 0;
        foreach (var (state, count) in grouped)
        {
            counts[SubjectStateCodec.ToCode(state)] = count;
            total += count;
        }

        return new SubjectCountsResponse(total, counts);
    }

    /// <inheritdoc />
    public async Task<(StudyCode StudyId, SiteCode? SiteId)?> GetSubjectScopeAsync(string subjectIdOrCode, CancellationToken ct = default)
    {
        var subject = await ResolveSubjectAsync(subjectIdOrCode, ct).ConfigureAwait(false);
        return subject is null ? null : (subject.StudyCode, subject.SiteCode);
    }

    /// <inheritdoc />
    public async Task<(StudyCode StudyCode, SiteCode? SiteCode, SubjectCode SubjectCode)?> GetSubjectLockScopeAsync(string subjectIdOrCode, CancellationToken ct = default)
    {
        var subject = await ResolveSubjectAsync(subjectIdOrCode, ct).ConfigureAwait(false);
        return subject is null ? null : (subject.StudyCode, subject.SiteCode, subject.SubjectCode);
    }

    /// <summary>
    /// Evaluates screening eligibility and transitions to <see cref="SubjectState.ScreenFailed"/> or
    /// <see cref="SubjectState.Enrolled"/> (SCN-005/SCN-007), single-lookup by domain code only (matching
    /// <c>01_spec.md</c> Rule 9); raise site
    /// #10's not-found is standardized onto <see cref="SubjectErrors.NotFound"/> rather than reproducing the
    /// legacy's distinct "Clinical subject not found." string. Resolves the acting user/reason from
    /// <see cref="ICurrentAuditContextAccessor"/> (MIG-SUBJ-017 — the one call site Rule 9 singles out for the
    /// legacy's <c>LookupError</c>-catch-vs-truthy-<c>or</c> idiom split, now unified onto this one accessor)
    /// rather than a caller-supplied <c>changeReason</c>, matching this method's interface signature (no such
    /// parameter exists on it, unlike <see cref="AdvanceStateAsync"/>/<see cref="UpdateDemographicsAsync"/>/
    /// <see cref="DeleteDemographicsAsync"/>). Delegates the actual eligibility verdict to the injected
    /// <c>screeningEligibility</c> constructor seam — the eligibility rule engine itself is out of this
    /// slice's scope per <c>01_spec.md</c>'s explicit boundary — then reuses <see cref="TransitionSubjectAsync"/> so a
    /// transition to <see cref="SubjectState.Enrolled"/> is gated by the exact same Rule 2 site-compliance
    /// check <see cref="AdvanceStateAsync"/> uses (SCN-005).
    /// </summary>
    public async Task<Result<SubjectResponse>> EvaluateAndTransitionScreeningAsync(string subjectId, CancellationToken ct)
    {
        var subject = await subjects.GetByCodeAsync(subjectId, ct).ConfigureAwait(false);
        if (subject is null)
        {
            return SubjectErrors.NotFound(subjectId);
        }

        var evaluateEligibility = screeningEligibility ?? throw new InvalidOperationException(
            "SubjectApplicationService was constructed without a screening-eligibility evaluator -- the " +
            "out-of-slice 'Func<...>/port' seam 03_tickets.md's MIG-SUBJ-019 describes. " +
            "EvaluateAndTransitionScreeningAsync cannot resolve an eligibility verdict without one.");
        bool eligible = await evaluateEligibility(subject, ct).ConfigureAwait(false);
        var target = eligible ? SubjectState.Enrolled : SubjectState.ScreenFailed;

        return await TransitionSubjectAsync(subject, target, auditContext.ChangeReason, ct).ConfigureAwait(false);
    }

    // ---- Shared helpers -------------------------------------------------------------------------------

    /// <summary>
    /// Rule 2 sovereign-site-activation gate (enforced only when <paramref name="target"/> is
    /// <see cref="SubjectState.Enrolled"/>) + <see cref="ClinicalSubject.TransitionTo"/> + the semantic
    /// <c>TRANSITION_&lt;STATE&gt;</c> audit write + the response built from the aggregate — shared by
    /// <see cref="AdvanceStateAsync"/> and <see cref="EvaluateAndTransitionScreeningAsync"/> so a subject
    /// targeting <see cref="SubjectState.Enrolled"/> at a non-compliant site is blocked, and a
    /// <c>BLOCKED_ENROLLMENT</c> audit entry written for that blocked attempt itself (not only for successes,
    /// matching the legacy's own behavior), identically through either entry point (SCN-005). Always uses
    /// <see cref="ICurrentAuditContextAccessor.UserId"/> for the audit <c>userId</c> — every caller resolves
    /// its own acting user the same way, so that argument is not threaded through as a parameter.
    /// </summary>
    private async Task<Result<SubjectResponse>> TransitionSubjectAsync(
        ClinicalSubject subject, SubjectState target, string changeReason, CancellationToken ct)
    {
        if (target == SubjectState.Enrolled)
        {
            var gate = await compliance.GetAsync(subject.StudyCode, subject.SiteCode, "SITE_ACTIVATION", ct).ConfigureAwait(false);
            if (gate is not { IsComplete: true })
            {
                // MIG-SUBJ-026 fix: this audit write was never committed. IAuditLogWriter.WriteAsync only
                // stages the entry on the shared DbContext's ChangeTracker (see its own doc comment: "commits
                // inside the same SaveChangesAsync call") -- without an explicit SaveChangesAsync before
                // returning, the pending entry was silently discarded the moment this scope's DbContext was
                // disposed, so no BLOCKED_ENROLLMENT row was ever actually persisted. Confirmed independently
                // two ways: (1) MIG-SUBJ-026's golden-master replay of INV-014/INV-015 (both exercise this
                // exact blocked-enrollment branch, one via a direct service call, one via a real HTTP PATCH)
                // found zero matching audit rows in either case; (2) SiteComplianceApplicationService
                // .ActivateSiteAsync's own analogous blocked-activation branch (MIG-SUBJ-020) already calls
                // `compliance.SaveChangesAsync(ct)` right after its own audit write, matching this method's
                // own doc comment's claim that the blocked path is audited "before returning the failure
                // result" -- this one call site just never actually added the save that claim depends on.
                await auditLog.WriteAsync(nameof(ClinicalSubject), subject.Id.ToString(), "BLOCKED_ENROLLMENT",
                    auditContext.UserId, changeReason, oldValues: null, newValues: null, ct).ConfigureAwait(false);
                await subjects.SaveChangesAsync(ct).ConfigureAwait(false);
                return SubjectErrors.BlockedEnrollment(subject.SiteCode);
            }
        }

        // Randomisation allocates an arm and a kit, so it is its own command, never a bare state change (#5607).
        if (target == SubjectState.Randomized)
        {
            return RandomizationErrors.RandomizeThroughAllocation();
        }

        // An emergency unblinding needs a clinical justification of at least 50 characters (PRD-SUB-005, #4982).
        if (target == SubjectState.Unblinded
            && changeReason.Trim().Length < SubjectAuthority.MinimumUnblindingReasonLength)
        {
            return SubjectErrors.UnblindingReasonTooShort(SubjectAuthority.MinimumUnblindingReasonLength);
        }

        if (target == SubjectState.Withdrawn
            && changeReason.Trim().Length < SubjectAuthority.MinimumWithdrawalReasonLength)
        {
            return SubjectErrors.WithdrawalReasonTooShort(SubjectAuthority.MinimumWithdrawalReasonLength);
        }

        if (kernelEnrollmentSynchronizer is not null
            && subject.KernelEnrollmentId is { } kernelId
            && kernelId != Guid.Empty
            && TryMapKernelEnrollmentStatus(target, out string kernelTargetStatus))
        {
            var syncResult = await kernelEnrollmentSynchronizer.SynchronizeStatusChangeAsync(
                kernelId,
                kernelTargetStatus,
                _clock.UtcNow,
                changeReason,
                ct).ConfigureAwait(false);
            if (syncResult.IsFailure)
            {
                return Result<SubjectResponse>.Failure(syncResult.Error!);
            }
        }

        // Unblinding records who broke the blind, why and when on the subject itself, not only in the audit
        // entry (#4951); every other target is a plain transition.
        DomainError? transitionError = target == SubjectState.Unblinded
            ? subject.Unblind(auditContext.UserId, changeReason, _clock).Error
            : subject.TransitionTo(target).Error;
        if (transitionError is not null)
        {
            return Result<SubjectResponse>.Failure(transitionError);
        }

        subject.ReasonForChange = changeReason;
        await auditLog.WriteAsync(nameof(ClinicalSubject), subject.Id.ToString(), $"TRANSITION_{SubjectStateCodec.ToCode(target)}",
            auditContext.UserId, changeReason, oldValues: null, newValues: null, ct).ConfigureAwait(false);
        await subjects.SaveChangesAsync(ct).ConfigureAwait(false);

        return SubjectResponse.FromAggregate(subject);
    }

    private static bool TryMapKernelEnrollmentStatus(SubjectState target, out string kernelStatus)
    {
        kernelStatus = target switch
        {
            SubjectState.Enrolled => "Enrolled",
            SubjectState.ScreenFailed => "ScreenFailed",
            SubjectState.Randomized => "Randomized",
            SubjectState.Active => "Active",
            SubjectState.Completed => "Completed",
            _ => string.Empty,
        };
        return kernelStatus.Length > 0;
    }

    /// <summary>
    /// Rule 9 dual-lookup: try the surrogate PK first, then the domain code — shared by
    /// <see cref="RecordConsentAsync"/> (MIG-SUBJ-018), <see cref="AdvanceStateAsync"/>/
    /// <see cref="UpdateDemographicsAsync"/>/<see cref="DeleteDemographicsAsync"/>, and
    /// <see cref="GetDetailAsync"/>, so the two-step lookup sequencing lives in exactly one place rather than
    /// being duplicated per call site. Returns <see langword="null"/> when neither lookup matches; callers are
    /// responsible for mapping that to <see cref="SubjectErrors.NotFound"/>.
    /// </summary>
    private Task<ClinicalSubject?> ResolveSubjectAsync(string subjectIdOrCode, CancellationToken ct) =>
        SubjectLookup.ResolveAsync(subjects, subjectIdOrCode, ct);

    /// <summary>
    /// Flattens the structured <see cref="DemographicsPayload"/> DTO into the free-form dictionary shape
    /// <see cref="IDemographicsEncryptionService.Encrypt"/> expects, using the same lowercase key names the
    /// legacy <c>demographics.py</c>/<c>eligibility_context.py</c> dictionaries use (<c>name</c>,
    /// <c>birthdate</c>, <c>gender</c>, <c>race</c>) so a decrypted round-trip matches the legacy shape byte
    /// for byte.
    /// </summary>
    private static IReadOnlyDictionary<string, object?> ToDictionary(DemographicsPayload demographics) =>
        new Dictionary<string, object?>
        {
            ["name"] = demographics.Name,
            ["birthdate"] = demographics.Birthdate,
            ["gender"] = demographics.Gender,
            ["race"] = demographics.Race,
        };
}
