using System;
using System.Collections.Generic;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Protocol.Design;
using Cadence.Products.Folio.Ecrf.Domain;

namespace Cadence.Products.Folio.Ecrf.Endpoints;

/// <summary>Body of <c>POST /api/v1/execution/forms</c>.</summary>
/// <param name="FormId">The new form's id; the kernel assigns one when absent. Retrying with the same idempotency key must send the same id.</param>
/// <param name="EnrollmentId">The participant's enrollment.</param>
/// <param name="CollectionSpecId">The CollectionSpec the form collects, from the protocol design.</param>
/// <param name="PlannedActivityId">The visit the form belongs to; null for an unscheduled or log form.</param>
/// <param name="CollectedAt">When the values were collected in the trial world.</param>
/// <param name="CollectedTimeZone">
/// The IANA zone the collection time was read in (<c>CORE-NFR-713</c>). When absent, the study site's zone is used: a UTC
/// time is recorded at the site's offset, and a time at another offset is refused.
/// </param>
public sealed record OpenFormRequest(
    Guid? FormId, Guid EnrollmentId, string CollectionSpecId, string? PlannedActivityId, DateTimeOffset CollectedAt, string? CollectedTimeZone = null);

/// <summary>Body of <c>PUT /api/v1/execution/forms/{formId}/values</c>: one page of values.</summary>
/// <param name="Values">At most one per item.</param>
public sealed record SaveFormValuesRequest(IReadOnlyList<FormValueRequest> Values);

/// <summary>One value of a page save.</summary>
/// <param name="ItemId">The item the value is for.</param>
/// <param name="Value">The value as entered, typed by its <c>type</c> member (ADR-2623); a reasoned missing value is a null flavor.</param>
/// <param name="ExpectedRevision">The revision the user edited: 0 for an item with no value yet.</param>
/// <param name="ObservationId">For a new value, the observation id the client chose; the kernel assigns one when absent.</param>
/// <param name="ObservedAt">When the value held, for a new value; the form's collection time when absent.</param>
/// <param name="ObservedTimeZone">
/// The IANA zone <paramref name="ObservedAt"/> was read in. When absent, the time is read in the form's zone, or else the
/// study site's: a UTC time is recorded at that zone's offset, and a time at another offset is refused.
/// </param>
public sealed record FormValueRequest(string ItemId, ObservationValue? Value, int ExpectedRevision, Guid? ObservationId, DateTimeOffset? ObservedAt, string? ObservedTimeZone = null);

/// <summary>A form after it was opened.</summary>
/// <param name="FormId">The form's id.</param>
/// <param name="EnrollmentId">Its enrollment.</param>
/// <param name="ProtocolVersionId">The protocol version that governs it (K-TIME-8).</param>
/// <param name="CollectionSpecId">What it collects.</param>
/// <param name="PlannedActivityId">Its visit, if any.</param>
/// <param name="CollectedAt">When its values were collected.</param>
/// <param name="Version">1 when opened, one more per save that changed a value.</param>
/// <param name="VisitTiming">Assessed visit timing (<c>Early</c>, <c>InWindow</c>, or <c>Late</c>) when scheduled on a timed activity.</param>
/// <param name="DaysFromTarget">Calendar days from the planned target date (negative when early, positive when late).</param>
/// <param name="DaysOutsideWindow">Calendar days outside the allowed visit window (0 when in window).</param>
/// <param name="TargetDate">Planned target date in site calendar time, when timed.</param>
/// <param name="WindowStart">First allowed date of the visit window, when timed.</param>
/// <param name="WindowEnd">Last allowed date of the visit window, when timed.</param>
/// <param name="DeviationCategory">Emitted deviation category (<c>VISIT_WINDOW</c>) when out of window, otherwise null.</param>
public sealed record FormStateResponse(
    Guid FormId,
    Guid EnrollmentId,
    Guid ProtocolVersionId,
    string CollectionSpecId,
    string? PlannedActivityId,
    DateTimeOffset CollectedAt,
    long Version,
    string? VisitTiming = null,
    int? DaysFromTarget = null,
    int? DaysOutsideWindow = null,
    DateOnly? TargetDate = null,
    DateOnly? WindowStart = null,
    DateOnly? WindowEnd = null,
    string? DeviationCategory = null)
{
    internal static FormStateResponse From(CollectionInstanceState state, VisitTimingAssessment? assessment = null)
    {
        var effective = assessment ?? state.VisitTimingAssessment;
        return new(
            state.CollectionInstanceId.Value,
            state.EnrollmentId.Value,
            state.ProtocolVersionId.Value,
            state.CollectionSpecId,
            state.PlannedActivityId,
            state.CollectedAt,
            state.Version,
            effective?.Timing.ToString(),
            effective?.DaysFromTarget,
            effective?.DaysOutsideWindow,
            effective?.Expected.Target,
            effective?.Expected.WindowStart,
            effective?.Expected.WindowEnd,
            VisitTimingEvaluator.DeviationCategoryOf(effective));
    }
}

/// <summary>Summary of an opened form for an enrollment's form list.</summary>
/// <param name="FormId">The form's id.</param>
/// <param name="EnrollmentId">Its enrollment.</param>
/// <param name="ParticipantId">The enrollment's participant.</param>
/// <param name="StudyId">The study.</param>
/// <param name="StudySiteId">The study site.</param>
/// <param name="ProtocolVersionId">The protocol version that governs it (K-TIME-8).</param>
/// <param name="CollectionSpecId">What it collects.</param>
/// <param name="PlannedActivityId">Its visit, if any.</param>
/// <param name="CollectedAt">When its values were collected.</param>
/// <param name="OpenedBy">Who opened it.</param>
/// <param name="OpenedAt">When it was opened.</param>
/// <param name="Version">1 when opened, one more per save that changed a value.</param>
/// <param name="Complete">Whether every required item has a value.</param>
/// <param name="ItemCount">Total items on the form.</param>
/// <param name="RecordedCount">Items on the form that currently hold a recorded value.</param>
/// <param name="CollectionTitle">The CollectionSpec's title in the governing protocol version, when present.</param>
/// <param name="MissingRequiredCount">Required items on the form that still lack a value.</param>
/// <param name="OpenQueryCount">Queries currently open against values on this form.</param>
/// <param name="AnsweredQueryCount">Queries on this form answered by the site and awaiting monitor review.</param>
/// <param name="VerifiedCount">Recorded items whose current revision holds an active source verification.</param>
/// <param name="UnverifiedCount">Recorded items whose current revision is not source-verified.</param>
/// <param name="Locked">Whether any hard lock covers the form or its broader scope.</param>
/// <param name="Frozen">Whether any freeze covers the form or its broader scope.</param>
/// <param name="LockCount">Active lock or freeze assertions covering the form.</param>
/// <param name="Signed">Whether an attestation signs the form's current content hash.</param>
/// <param name="SignatureSuperseded">Whether the form was signed earlier and has changed since.</param>
/// <param name="SignatureCount">Total attestations recorded over this form.</param>
/// <param name="OpenErrorFindingCount">Active Open or Investigating Error validation findings targeting this form.</param>
/// <param name="ReadinessBlockers">Diagnostic blockers preventing completeness, signature, or scope lock when non-empty.</param>
/// <param name="VisitTiming">Assessed visit timing (<c>Early</c>, <c>InWindow</c>, or <c>Late</c>) when scheduled on a timed activity.</param>
/// <param name="DaysFromTarget">Calendar days from the planned target date (negative when early, positive when late).</param>
/// <param name="DaysOutsideWindow">Calendar days outside the allowed visit window (0 when in window).</param>
/// <param name="TargetDate">Planned target date in site calendar time, when timed.</param>
/// <param name="WindowStart">First allowed date of the visit window, when timed.</param>
/// <param name="WindowEnd">Last allowed date of the visit window, when timed.</param>
/// <param name="DeviationCategory">Emitted deviation category (<c>VISIT_WINDOW</c>) when out of window, otherwise null.</param>
public sealed record FormSummaryResponse(
    Guid FormId,
    Guid EnrollmentId,
    Guid ParticipantId,
    Guid StudyId,
    Guid StudySiteId,
    Guid ProtocolVersionId,
    string CollectionSpecId,
    string? PlannedActivityId,
    DateTimeOffset CollectedAt,
    string OpenedBy,
    DateTimeOffset OpenedAt,
    long Version,
    bool Complete,
    int ItemCount,
    int RecordedCount,
    string? CollectionTitle = null,
    int MissingRequiredCount = 0,
    int OpenQueryCount = 0,
    int AnsweredQueryCount = 0,
    int VerifiedCount = 0,
    int UnverifiedCount = 0,
    bool Locked = false,
    bool Frozen = false,
    int LockCount = 0,
    bool Signed = false,
    bool SignatureSuperseded = false,
    int SignatureCount = 0,
    int OpenErrorFindingCount = 0,
    IReadOnlyList<string>? ReadinessBlockers = null,
    string? VisitTiming = null,
    int? DaysFromTarget = null,
    int? DaysOutsideWindow = null,
    DateOnly? TargetDate = null,
    DateOnly? WindowStart = null,
    DateOnly? WindowEnd = null,
    string? DeviationCategory = null)
{
    internal static FormSummaryResponse From(
        CollectionInstanceSummary summary,
        int? openQueryCount = null,
        int? answeredQueryCount = null,
        VisitTimingAssessment? assessment = null)
    {
        var effectiveOpen = openQueryCount ?? summary.OpenQueryCount;
        var effectiveAnswered = answeredQueryCount ?? summary.AnsweredQueryCount;
        var complete = summary.Complete && CollectionReadiness.IsComplete(
            summary.MissingRequiredCount,
            effectiveOpen,
            effectiveAnswered,
            summary.OpenErrorFindingCount);
        var blockers = CollectionReadiness.BuildBlockers(
            missingRequired: null,
            summary.MissingRequiredCount,
            effectiveOpen,
            effectiveAnswered,
            summary.OpenErrorFindingCount);
        return new(
            summary.CollectionInstanceId.Value,
            summary.EnrollmentId.Value,
            summary.ParticipantId.Value,
            summary.StudyId.Value,
            summary.StudySiteId.Value,
            summary.ProtocolVersionId.Value,
            summary.CollectionSpecId,
            summary.PlannedActivityId,
            summary.CollectedAt,
            summary.OpenedBy,
            summary.OpenedAt,
            summary.Version,
            complete,
            summary.ItemCount,
            summary.RecordedCount,
            summary.CollectionTitle,
            summary.MissingRequiredCount,
            effectiveOpen,
            effectiveAnswered,
            summary.VerifiedCount,
            summary.UnverifiedCount,
            summary.Locked,
            summary.Frozen,
            summary.LockCount,
            summary.Signed,
            summary.SignatureSuperseded,
            summary.SignatureCount,
            summary.OpenErrorFindingCount,
            blockers,
            assessment?.Timing.ToString(),
            assessment?.DaysFromTarget,
            assessment?.DaysOutsideWindow,
            assessment?.Expected.Target,
            assessment?.Expected.WindowStart,
            assessment?.Expected.WindowEnd,
            VisitTimingEvaluator.DeviationCategoryOf(assessment));
    }
}
