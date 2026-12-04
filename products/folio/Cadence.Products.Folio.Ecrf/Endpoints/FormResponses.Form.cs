using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Products.Folio.Ecrf.Domain;

namespace Cadence.Products.Folio.Ecrf.Endpoints;

/// <summary>A form as a form screen shows it.</summary>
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
/// <param name="Complete">Whether every required item has a value (a reasoned missing value counts).</param>
/// <param name="MissingRequired">The required items without a value, in layout order.</param>
/// <param name="Items">Every item in layout order, with its value when it has one.</param>
/// <param name="Locks">The locks in force over the form, widest scope first (spec §10.5).</param>
/// <param name="Assertions">Verifications, queries and answers about its values, oldest first (spec §8.2).</param>
/// <param name="Signatures">The signatures over it, oldest first (spec §9.5).</param>
/// <param name="ContentHash">The hash a signature over the current values binds to: send it to sign them (#5463); null while
/// the form has no values.</param>
/// <param name="CollectionTitle">The CollectionSpec's title in the governing protocol version, when present.</param>
/// <param name="CanSign">Whether the current caller holds <c>collection.sign</c> over the form's enrollment.</param>
/// <param name="OpenQueryCount">Un-retracted clinical queries on this form awaiting an answer.</param>
/// <param name="AnsweredQueryCount">Un-retracted clinical queries on this form answered by the site and awaiting monitor closure.</param>
/// <param name="OpenErrorFindingCount">Active Open or Investigating Error validation findings targeting this form.</param>
/// <param name="ReadinessBlockers">Diagnostic blockers preventing completeness, signature, or scope lock when non-empty.</param>
/// <param name="VisitTiming">Assessed visit timing (<c>Early</c>, <c>InWindow</c>, or <c>Late</c>) when scheduled on a timed activity.</param>
/// <param name="DaysFromTarget">Calendar days from the planned target date (negative when early, positive when late).</param>
/// <param name="DaysOutsideWindow">Calendar days outside the allowed visit window (0 when in window).</param>
/// <param name="TargetDate">Planned target date in site calendar time, when timed.</param>
/// <param name="WindowStart">First allowed date of the visit window, when timed.</param>
/// <param name="WindowEnd">Last allowed date of the visit window, when timed.</param>
/// <param name="DeviationCategory">Emitted deviation category (<c>VISIT_WINDOW</c>) when out of window, otherwise null.</param>
/// <param name="CanRecord">Whether the current caller holds <c>collection.record</c> (including active delegation and protocol training qualification) over the form's enrollment.</param>
/// <param name="CaptureExplanation">Masked ADR-2482 authorization explanation when <paramref name="CanRecord"/> is false (K-AUTH-5, K-AUTH-6).</param>
public sealed record FormResponse(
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
    IReadOnlyList<string> MissingRequired,
    IReadOnlyList<FormItemResponse> Items,
    IReadOnlyList<FormLockResponse> Locks,
    IReadOnlyList<FormAssertionResponse> Assertions,
    IReadOnlyList<FormSignatureResponse> Signatures,
    string? ContentHash,
    string? CollectionTitle = null,
    bool CanSign = true,
    int OpenQueryCount = 0,
    int AnsweredQueryCount = 0,
    int OpenErrorFindingCount = 0,
    IReadOnlyList<string>? ReadinessBlockers = null,
    string? VisitTiming = null,
    int? DaysFromTarget = null,
    int? DaysOutsideWindow = null,
    DateOnly? TargetDate = null,
    DateOnly? WindowStart = null,
    DateOnly? WindowEnd = null,
    string? DeviationCategory = null,
    bool CanRecord = true,
    ProblemExplanation? CaptureExplanation = null)
{
    /// <summary>
    /// Shapes the kernel's record for a form screen: items in <paramref name="layout"/> order (the specification's order
    /// when null), then any item the layout does not name, and completeness derived from required items, active queries,
    /// and active Error validation findings.
    /// </summary>
    internal static FormResponse From(
        CollectionInstanceRecord record,
        IReadOnlyList<string>? layout,
        bool canSign = true,
        IReadOnlySet<string>? blindedItemIds = null,
        IReadOnlySet<ObservationId>? blindedObservationIds = null,
        int? openQueryCount = null,
        int? answeredQueryCount = null,
        VisitTimingAssessment? assessment = null,
        bool canRecord = true,
        ProblemExplanation? captureExplanation = null)
    {
        var specification = record.Items.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var values = record.Values.ToDictionary(v => v.ItemId, StringComparer.Ordinal);
        var order = (layout ?? [.. record.Items.Select(i => i.Id)])
            .Concat(record.Items.Select(i => i.Id))
            .Concat(record.Values.Select(v => v.ItemId))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var items = order
            .Select(id =>
            {
                var specItem = specification.GetValueOrDefault(id);
                var currentValue = values.GetValueOrDefault(id);
                var isBlinded = (blindedItemIds is not null && blindedItemIds.Contains(id))
                    || (currentValue is not null && (currentValue.ObservationId.IsEmpty
                        || (blindedObservationIds is not null && blindedObservationIds.Contains(currentValue.ObservationId))));
                return FormItemResponse.From(
                    id,
                    specItem,
                    currentValue,
                    isBlinded,
                    record.ItemCodelists?.GetValueOrDefault(id));
            })
            .ToList();
        var missing = items
            .Where(i => i.Required && (i.Value is null || i.Value is MissingValue { Reason: NullFlavor.NotAsked }))
            .Select(i => i.ItemId)
            .ToList();
        var recordedCount = record.Values.Count(v => v.Value is not null and not MissingValue { Reason: NullFlavor.NotAsked });
        var effectiveOpen = openQueryCount ?? record.OpenQueryCount;
        var effectiveAnswered = answeredQueryCount ?? record.AnsweredQueryCount;
        var complete = (items.Count == 0 || recordedCount > 0)
            && CollectionReadiness.IsComplete(
                missing.Count,
                effectiveOpen,
                effectiveAnswered,
                record.OpenErrorFindingCount);
        var blockers = CollectionReadiness.BuildBlockers(
            missing,
            missing.Count,
            effectiveOpen,
            effectiveAnswered,
            record.OpenErrorFindingCount);

        var hasBlinded = (blindedItemIds is { Count: > 0 })
            || (blindedObservationIds is { Count: > 0 })
            || items.Any(i => i.Value is MissingValue { Reason: NullFlavor.Masked });
        var blindedObsGuids = blindedObservationIds is { Count: > 0 }
            ? blindedObservationIds.Select(o => o.Value).ToHashSet()
            : null;
        var blindedQueryGuids = blindedObsGuids is not null
            ? record.Assertions
                .Where(assertion => assertion.Kind == AssertionKind.Queried
                    && assertion.Target.Kind == NodeKinds.Observation
                    && blindedObsGuids.Contains(assertion.Target.Id))
                .Select(assertion => assertion.AssertionId.Value)
                .ToHashSet()
            : [];

        return new(
            record.CollectionInstanceId.Value,
            record.EnrollmentId.Value,
            record.ParticipantId.Value,
            record.StudyId.Value,
            record.StudySiteId.Value,
            record.ProtocolVersionId.Value,
            record.CollectionSpecId,
            record.PlannedActivityId,
            record.CollectedAt,
            record.OpenedBy,
            record.OpenedAt,
            record.Version,
            complete,
            missing,
            items,
            [.. record.Locks.Select(l =>
            {
                var isBlindedLock = l.Masked
                    || (blindedObsGuids is not null
                        && l.Scope.Kind == NodeKinds.Observation
                        && blindedObsGuids.Contains(l.Scope.Id));
                return isBlindedLock
                    ? new FormLockResponse(l.LockId.Value, l.Kind.ToString(), "masked", l.LockedAt, "masked", "masked")
                    : new FormLockResponse(l.LockId.Value, l.Kind.ToString(), l.Scope.ToString(), l.LockedAt, l.LockedBy, l.ReasonForChange);
            })],
            [.. record.Assertions.Select(a =>
            {
                var isBlindedAssertion = a.Masked
                    || (blindedObsGuids is not null
                        && ((a.Target.Kind == NodeKinds.Observation && blindedObsGuids.Contains(a.Target.Id))
                            || (a.Kind == AssertionKind.QueryAnswered && a.Target.Kind == NodeKinds.Assertion && blindedQueryGuids.Contains(a.Target.Id))));
                if (isBlindedAssertion)
                {
                    var maskedText = a.Text is null ? null : "masked";
                    return new FormAssertionResponse(
                        a.AssertionId.Value,
                        a.Kind.ToString(),
                        "masked",
                        a.Revision,
                        maskedText,
                        "masked",
                        a.AssertedAt,
                        "masked",
                        a.RetractedAt);
                }

                return new FormAssertionResponse(
                    a.AssertionId.Value,
                    a.Kind.ToString(),
                    a.Target.ToString(),
                    a.Revision,
                    a.Text,
                    a.AssertedBy,
                    a.AssertedAt,
                    a.ReasonForChange,
                    a.RetractedAt);
            })],
            [.. record.Attestations.Select(s => FormSignatureResponse.From(s, blindedItemIds, blindedObservationIds))],
            hasBlinded ? null : record.ContentHash,
            record.CollectionTitle,
            canSign,
            effectiveOpen,
            effectiveAnswered,
            record.OpenErrorFindingCount,
            blockers,
            assessment?.Timing.ToString(),
            assessment?.DaysFromTarget,
            assessment?.DaysOutsideWindow,
            assessment?.Expected.Target,
            assessment?.Expected.WindowStart,
            assessment?.Expected.WindowEnd,
            VisitTimingEvaluator.DeviationCategoryOf(assessment),
            canRecord,
            captureExplanation);
    }
}
