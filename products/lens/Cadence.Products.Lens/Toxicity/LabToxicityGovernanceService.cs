using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Toxicity;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Lens.Toxicity;

internal sealed class NullLensToxicityEventPublisher : ILensToxicityEventPublisher
{
    public Task PublishGrade3ToxicityDetectedAsync(LensGrade3ToxicityDetected notification, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

/// <summary>
/// Application service for Lens CTCAE v5.0 toxicity evaluation, Hy's Law screening, and
/// Investigator staged adverse-event review governance persisted in schema <c>lens</c>.
/// </summary>
internal sealed class LabToxicityGovernanceService(
    LensDbContext db,
    IGxPScopeGuard scope,
    IGxPClock clock,
    IGxPClinicalWriteLock writeLock,
    ILensToxicityEventPublisher eventPublisher) : ILabToxicityGovernanceService
{
    public async Task<Result<IReadOnlyList<StagedAdverseEventReviewResponse>>> ListQueueAsync(
        GxPCallerContext caller,
        ClinicalStudyId? studyKey = null,
        ClinicalSiteId? siteKey = null,
        string? reviewStatus = "STAGED_FOR_INVESTIGATOR_REVIEW",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return DomainError.Forbidden("LENS.OUTSIDE_SCOPE", "Authenticated tenant-scoped caller is required.");
        }

        if (studyKey is { IsEmpty: false } study && !LensScope.CanAccess(scope, caller, study, siteKey))
        {
            return DomainError.Forbidden("LENS.OUTSIDE_SCOPE", "The requested toxicity queue is outside the caller's scope.");
        }

        if (studyKey is null && !caller.AssignedStudies.Contains("*") && caller.AssignedStudies.Count == 0)
        {
            return DomainError.Forbidden("LENS.OUTSIDE_SCOPE", "Caller has no assigned study scope.");
        }

        IQueryable<StagedAdverseEventReview> query = db.StagedAdverseEventReviews.AsNoTracking()
            .Where(r => r.TenantId == caller.TenantId && !r.IsDeleted);

        if (studyKey is { IsEmpty: false } s)
        {
            query = query.Where(r => r.StudyKey == s);
        }

        if (siteKey is { IsEmpty: false } site)
        {
            query = query.Where(r => r.SiteKey == site);
        }

        if (!string.IsNullOrWhiteSpace(reviewStatus))
        {
            string normalizedStatus = reviewStatus.Trim();
            query = query.Where(r => r.ReviewStatus == normalizedStatus);
        }

        List<StagedAdverseEventReview> rows = await query
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<StagedAdverseEventReviewResponse> scoped = rows
            .Where(r => LensScope.CanAccess(scope, caller, r.StudyKey, r.SiteKey))
            .Select(MapToResponse)
            .ToList();

        return Result<IReadOnlyList<StagedAdverseEventReviewResponse>>.Success(scoped);
    }

    public async Task<StagedAdverseEventReviewResponse?> GetReviewByIdAsync(
        GxPCallerContext caller,
        string reviewId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!Guid.TryParse(reviewId, out Guid id) || caller.TenantId.IsEmpty)
        {
            return null;
        }

        StagedAdverseEventReview? row = await db.StagedAdverseEventReviews.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == id && r.TenantId == caller.TenantId && !r.IsDeleted, cancellationToken)
            .ConfigureAwait(false);

        return row is null ? null : MapToResponse(row);
    }

    public async Task<Result<StagedAdverseEventReviewResponse>> StageReviewAsync(
        GxPCallerContext caller,
        StageAdverseEventReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        if (caller.TenantId.IsEmpty || string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return DomainError.Forbidden("LENS.OUTSIDE_SCOPE", "Authenticated tenant-scoped caller is required.");
        }

        if (request.StudyKey.IsEmpty || request.ParticipantKey.IsEmpty || string.IsNullOrWhiteSpace(request.TestCode))
        {
            return DomainError.Validation("LENS.INVALID_REQUEST", "Provide valid study, participant, and test code.");
        }

        if (string.IsNullOrWhiteSpace(request.ReasonForChange))
        {
            return DomainError.Validation("REASON_FOR_CHANGE_REQUIRED", "Mandatory GxP 21 CFR Part 11 justification reason is required.");
        }

        if (!LensScope.CanAccess(scope, caller, request.StudyKey, request.SiteKey))
        {
            return DomainError.Forbidden("LENS.OUTSIDE_SCOPE", "The staged review is outside the caller's clinical scope.");
        }

        if (!await writeLock.IsWritableAsync(
            request.StudyKey.ToString(),
            request.SiteKey?.ToString(),
            request.ParticipantKey.ToString(),
            cancellationToken).ConfigureAwait(false))
        {
            return DomainError.Conflict("LENS.SCOPE_NOT_WRITABLE", "The kernel did not confirm write access to the clinical scope.");
        }

        var review = StagedAdverseEventReview.Create(
            tenantId: caller.TenantId,
            studyKey: request.StudyKey,
            participantKey: request.ParticipantKey,
            testCode: request.TestCode,
            testName: request.TestName,
            labValue: request.LabValue,
            unit: request.Unit,
            ctcaeGrade: request.CtcaeGrade,
            toxicityTerm: request.ToxicityTerm,
            clinicalDescription: request.ClinicalDescription,
            isHysLawWarning: request.IsHysLawWarning,
            isDeltaCheckAlert: request.IsDeltaCheckAlert,
            deltaPercentage: request.DeltaPercentage,
            createdBy: caller.ActorId,
            reasonForChange: request.ReasonForChange,
            createdAtUtc: clock.UtcNow.UtcDateTime,
            siteKey: request.SiteKey,
            visitKey: request.VisitKey,
            observationRevisionId: request.ObservationRevisionId,
            gradingScale: request.GradingScale);

        await db.ExecuteGxPProductWriteAsync(_ =>
        {
            db.StagedAdverseEventReviews.Add(review);
            return Task.FromResult(true);
        }, cancellationToken).ConfigureAwait(false);

        return Result<StagedAdverseEventReviewResponse>.Success(MapToResponse(review));
    }

    public async Task<Result<StagedAdverseEventActionResponse>> ExecuteActionAsync(
        GxPCallerContext caller,
        string reviewId,
        StagedAdverseEventActionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.ReasonForChange))
        {
            return DomainError.Validation("REASON_FOR_CHANGE_REQUIRED", "Mandatory GxP 21 CFR Part 11 justification reason is required.");
        }

        if (!Guid.TryParse(reviewId, out Guid id))
        {
            return DomainError.NotFound("REVIEW_NOT_FOUND", $"Staged adverse event review '{reviewId}' not found.");
        }

        string actionUpper = request.Action?.Trim().ToUpperInvariant() ?? string.Empty;
        if (actionUpper is not ("CONFIRM" or "DISMISS" or "ESCALATE_SAE"))
        {
            return DomainError.Validation("INVALID_ACTION", $"Unsupported review action '{request.Action}'. Must be CONFIRM, DISMISS, or ESCALATE_SAE.");
        }

        StagedAdverseEventReview? probe = await db.StagedAdverseEventReviews.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == id && r.TenantId == caller.TenantId && !r.IsDeleted, cancellationToken)
            .ConfigureAwait(false);
        if (probe is null)
        {
            return DomainError.NotFound("REVIEW_NOT_FOUND", $"Staged adverse event review '{reviewId}' not found.");
        }

        if (!LensScope.CanAccess(scope, caller, probe.StudyKey, probe.SiteKey))
        {
            return DomainError.Forbidden("LENS.OUTSIDE_SCOPE", "The staged adverse event review is outside the caller's scope.");
        }

        if (!await writeLock.IsWritableAsync(
            probe.StudyKey.ToString(),
            probe.SiteKey?.ToString(),
            probe.ParticipantKey.ToString(),
            cancellationToken).ConfigureAwait(false))
        {
            return DomainError.Conflict("LENS.SCOPE_NOT_WRITABLE", "The kernel did not confirm write access to the clinical scope.");
        }

        DateTimeOffset now = clock.UtcNow;
        LensGrade3ToxicityDetected? notification = null;

        Result<StagedAdverseEventActionResponse> outcome = await db.ExecuteGxPProductWriteAsync<Result<StagedAdverseEventActionResponse>>(async ct =>
        {
            StagedAdverseEventReview? review = await db.StagedAdverseEventReviews
                .SingleOrDefaultAsync(r => r.Id == id && r.TenantId == caller.TenantId && !r.IsDeleted, ct)
                .ConfigureAwait(false);
            if (review is null)
            {
                return DomainError.NotFound("REVIEW_NOT_FOUND", $"Staged adverse event review '{reviewId}' not found.");
            }

            string reason = request.ReasonForChange.Trim();
            string message;
            switch (actionUpper)
            {
                case "CONFIRM":
                    review.Confirm(caller.ActorId, request.InvestigatorNotes, reason, now);
                    notification = BuildNotification(review, now);
                    message = "Staged AE review confirmed successfully.";
                    break;
                case "DISMISS":
                    review.Dismiss(caller.ActorId, request.InvestigatorNotes, reason, now);
                    message = "Staged AE review dismissed successfully.";
                    break;
                default:
                    review.Escalate(caller.ActorId, request.InvestigatorNotes, reason, now);
                    notification = BuildNotification(review, now);
                    message = "Staged AE escalated to SAE successfully.";
                    break;
            }

            return new StagedAdverseEventActionResponse(
                Id: review.Id.ToString("D"),
                ReviewStatus: review.ReviewStatus,
                ActionTaken: actionUpper,
                Message: message,
                Timestamp: now);
        }, cancellationToken).ConfigureAwait(false);

        if (outcome.IsSuccess && notification is not null)
        {
            await eventPublisher.PublishGrade3ToxicityDetectedAsync(notification, cancellationToken).ConfigureAwait(false);
        }

        return outcome;
    }

    public Task<Result<LabToxicityEvaluateResponse>> EvaluateAsync(
        LabToxicityEvaluateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var engine = new LabToxicityGradingEngine();
        DateTimeOffset evalTime = request.EvaluatedAt ?? clock.UtcNow;

        var result = engine.EvaluateObservation(
            testCode: request.TestCode,
            value: request.Value,
            unit: request.Unit,
            evaluatedAt: evalTime,
            refLow: request.RefLow,
            refHigh: request.RefHigh,
            baselineValue: request.BaselineValue);

        bool isHysLaw = result.IsHysLawWarning;
        string cUpper = request.TestCode.Trim().ToUpperInvariant();
        if (cUpper is "ALT" or "SGPT" or "ALAT" && request.RefHigh is > 0)
        {
            var hys = LabToxicityGradingEngine.EvaluateHysLaw(
                alt: request.Value, ast: 0, tbil: 0, alkp: 0,
                altUln: request.RefHigh.Value, astUln: 50, tbilUln: 1.2, alkpUln: 120,
                evaluatedAt: evalTime);
            if (hys.IsHysLawMet)
            {
                isHysLaw = true;
            }
        }

        var response = new LabToxicityEvaluateResponse(
            TestCode: result.TestCode,
            TestName: result.TestName,
            ObservedValue: result.ObservedValue,
            Unit: result.Unit,
            CtcaeGrade: (int)result.Grade,
            GradingScale: result.Scale,
            ToxicityDescription: result.Description,
            IsCriticalAeTrigger: result.IsCriticalAeTrigger,
            IsHysLawWarning: isHysLaw,
            IsDeltaCheckAlert: result.IsDeltaCheckAlert,
            DeltaPercentage: result.DeltaPercentage);

        return Task.FromResult(Result<LabToxicityEvaluateResponse>.Success(response));
    }

    private static LensGrade3ToxicityDetected BuildNotification(StagedAdverseEventReview review, DateTimeOffset now) =>
        new(
            ReviewId: review.Id,
            StudyKey: review.StudyKey,
            ParticipantKey: review.ParticipantKey,
            SiteKey: review.SiteKey,
            TestCode: review.TestCode,
            TestName: review.TestName,
            LabValue: review.LabValue,
            Unit: review.Unit,
            CtcaeGrade: review.CtcaeGrade,
            ToxicityTerm: review.ToxicityTerm,
            IsHysLawWarning: review.IsHysLawWarning,
            DetectedAt: now);

    private static StagedAdverseEventReviewResponse MapToResponse(StagedAdverseEventReview r) =>
        new(
            Id: r.Id.ToString("D"),
            StudyKey: r.StudyKey,
            SiteKey: r.SiteKey,
            ParticipantKey: r.ParticipantKey,
            VisitKey: r.VisitKey,
            ObservationRevisionId: r.ObservationRevisionId?.ToString("D"),
            TestCode: r.TestCode,
            TestName: r.TestName,
            LabValue: r.LabValue,
            Unit: r.Unit,
            CtcaeGrade: r.CtcaeGrade,
            GradingScale: r.GradingScale,
            ToxicityTerm: r.ToxicityTerm,
            ClinicalDescription: r.ClinicalDescription,
            IsHysLawWarning: r.IsHysLawWarning,
            IsDeltaCheckAlert: r.IsDeltaCheckAlert,
            DeltaPercentage: r.DeltaPercentage,
            ReviewStatus: r.ReviewStatus,
            ReviewedBy: r.ReviewedBy,
            ReviewedAt: r.ReviewedAt,
            InvestigatorNotes: r.InvestigatorNotes,
            VersionIndex: r.VersionIndex,
            IsDeleted: r.IsDeleted,
            CreatedAt: r.CreatedAt);
}
