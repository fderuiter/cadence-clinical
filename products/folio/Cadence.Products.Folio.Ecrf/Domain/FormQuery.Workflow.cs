using System;
using System.Linq;

using Cadence.Kernel;
using Cadence.Kernel.Domain.Bitemporal;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Time;

namespace Cadence.Products.Folio.Ecrf.Domain;

public sealed partial class FormQuery
{
    /// <summary>
    /// Closes a query and retracts its kernel <c>Queried</c> assertion. Enforces separation of duties on manual queries:
    /// open manual queries cannot be closed directly, and answered manual queries cannot be closed by <see cref="LastAnsweredBy"/>.
    /// </summary>
    public FormQueryCloseOutcome Close(string note, AssertionId retractionId, string by, DateTimeOffset at, string? reasonForChange = null)
    {
        if (Status is FormQueryStatus.Closed or FormQueryStatus.Cancelled)
        {
            return new FormQueryCloseOutcome(null, FormQueryCloseDenial.InvalidTransition);
        }

        if (Origin == FormQueryOrigin.Manual)
        {
            if (Status != FormQueryStatus.Answered)
            {
                return new FormQueryCloseOutcome(null, FormQueryCloseDenial.InvalidTransition);
            }

            if (!string.IsNullOrWhiteSpace(LastAnsweredBy)
                && string.Equals(by, LastAnsweredBy, StringComparison.Ordinal))
            {
                return new FormQueryCloseOutcome(null, FormQueryCloseDenial.SeparationOfDuties);
            }
        }

        var trimmed = Text(note);
        var normalizedReason = NormalizeReason(reasonForChange, trimmed);
        var recordedAt = NextInstant(at);
        SupersedeCurrent(recordedAt);

        Status = FormQueryStatus.Closed;
        StatusSince = recordedAt;
        DueAt = null;
        EscalatedAt = null;

        AppendPeriod(recordedAt, recordedAt, by, normalizedReason);
        AppendMessage(FormQueryMessageKind.Closed, trimmed, by, normalizedReason, recordedAt);
        return new FormQueryCloseOutcome(new KernelAssertionStep(KernelAssertionStepKind.Retract, retractionId, KernelQueryId, null));
    }

    /// <summary>An open or answered query is withdrawn as raised in error; the kernel query is retracted.</summary>
    /// <returns>The kernel step, or null when the query is closed or cancelled.</returns>
    public KernelAssertionStep? Cancel(string note, AssertionId retractionId, string by, DateTimeOffset at, string? reasonForChange = null)
    {
        if (Status is not (FormQueryStatus.Open or FormQueryStatus.Answered))
        {
            return null;
        }

        var trimmed = Text(note);
        var normalizedReason = NormalizeReason(reasonForChange, trimmed);
        var recordedAt = NextInstant(at);
        SupersedeCurrent(recordedAt);

        Status = FormQueryStatus.Cancelled;
        StatusSince = recordedAt;
        DueAt = null;
        EscalatedAt = null;

        AppendPeriod(recordedAt, recordedAt, by, normalizedReason);
        AppendMessage(FormQueryMessageKind.Cancelled, trimmed, by, normalizedReason, recordedAt);
        return new KernelAssertionStep(KernelAssertionStepKind.Retract, retractionId, KernelQueryId, null);
    }

    /// <summary>
    /// Escalates an open query that has reached or passed its 14-day <see cref="DueAt"/> timestamp to
    /// <see cref="FormQueryPriority.High"/> and records <see cref="EscalatedAt"/> in bitemporal history.
    /// </summary>
    public bool Escalate(string by, DateTimeOffset at, string reasonForChange = "")
    {
        var checkAt = KernelTimestamps.ToStoredPrecision(at);
        if (Status != FormQueryStatus.Open || EscalatedAt is not null || DueAt is not { } due || checkAt < due)
        {
            return false;
        }

        var recordedAt = NextInstant(checkAt);
        var note = $"Query open past {OpenSlaDays} calendar days; escalated to high priority.";
        var normalizedReason = NormalizeReason(reasonForChange, note);
        SupersedeCurrent(recordedAt);

        Priority = FormQueryPriority.High;
        EscalatedAt = recordedAt;

        AppendPeriod(recordedAt, recordedAt, by, normalizedReason);
        AppendMessage(FormQueryMessageKind.Escalated, note, by, normalizedReason, recordedAt);
        return true;
    }

    /// <summary>
    /// Reconstructs the query's state at <paramref name="validAt"/> as known at <paramref name="knownAt"/>, or null when
    /// the query had not yet been opened or recorded at those coordinates.
    /// </summary>
    public FormQueryTemporalSnapshot? StateAsOf(DateTimeOffset validAt, DateTimeOffset knownAt)
    {
        var v = KernelTimestamps.ToStoredPrecision(validAt);
        var k = KernelTimestamps.ToStoredPrecision(knownAt);
        var period = _periods.SingleOrDefault(p => p.Period.IsEffectiveAsOf(v, k));
        if (period is null)
        {
            return null;
        }

        var messages = _messageRecords
            .Where(m => m.RecordedAt <= v && m.RecordedAt <= k)
            .OrderBy(m => m.Sequence)
            .Select(m => m.ToMessage())
            .ToList();
        if (messages.Count == 0 && _messageRecords.Count > 0)
        {
            messages.Add(_messageRecords.OrderBy(m => m.Sequence).First().ToMessage());
        }

        return new FormQueryTemporalSnapshot(
            period.Status,
            period.OwnerRole,
            period.Assignee,
            period.Priority,
            period.StatusSince,
            period.DueAt,
            period.EscalatedAt,
            period.LastAnsweredBy,
            messages);
    }

    private FormQueryPeriod CurrentPeriod() =>
        _periods.SingleOrDefault(p => p.IsCurrent)
        ?? throw new InvalidOperationException($"FormQuery {Id} has no current bitemporal period; load it with its periods.");

    private DateTimeOffset NextInstant(DateTimeOffset at)
    {
        var stored = KernelTimestamps.ToStoredPrecision(at);
        var current = CurrentPeriod();
        var minNext = current.Period.Recorded.Start > current.Period.Valid.Start
            ? current.Period.Recorded.Start
            : current.Period.Valid.Start;
        return stored <= minNext ? minNext.AddMicroseconds(1) : stored;
    }

    private void SupersedeCurrent(DateTimeOffset effectiveAndRecordedAt)
    {
        var current = CurrentPeriod();
        current.Supersede(effectiveAndRecordedAt);
        _periods.Add(new FormQueryPeriod(
            Guid.CreateVersion7(),
            TenantId,
            Id,
            current.Status,
            current.OwnerRole,
            current.Assignee,
            current.Priority,
            current.StatusSince,
            current.DueAt,
            current.EscalatedAt,
            current.LastAnsweredBy,
            current.KernelQueryId,
            current.KernelAnswerId,
            current.RecordedBy,
            current.ReasonForChange,
            new TemporalPeriod(new TimeRange(current.Period.Valid.Start, effectiveAndRecordedAt), TimeRange.From(effectiveAndRecordedAt))));
    }

    private void AppendPeriod(DateTimeOffset validFrom, DateTimeOffset recordedAt, string by, string reasonForChange) =>
        _periods.Add(new FormQueryPeriod(
            Guid.CreateVersion7(),
            TenantId,
            Id,
            Status,
            OwnerRole,
            Assignee,
            Priority,
            StatusSince,
            DueAt,
            EscalatedAt,
            LastAnsweredBy,
            KernelQueryId,
            KernelAnswerId,
            by,
            reasonForChange,
            new TemporalPeriod(TimeRange.From(validFrom), TimeRange.From(recordedAt))));

    private void AppendMessage(FormQueryMessageKind kind, string text, string by, string reasonForChange, DateTimeOffset at) =>
        _messageRecords.Add(new FormQueryMessageRecord(
            Guid.CreateVersion7(),
            TenantId,
            Id,
            _messageRecords.Count + 1,
            kind,
            text,
            by,
            reasonForChange,
            at));

    private static string Text(string text) =>
        IsText(text) ? text.Trim() : throw new ArgumentException($"Query text is non-empty and at most {AssertionText.MaxLength} characters.", nameof(text));

    private static string NormalizeReason(string? reason, string fallback) =>
        string.IsNullOrWhiteSpace(reason) ? fallback : reason.Trim();

    private static string? NormalizeAssignee(string? assignee)
    {
        if (string.IsNullOrWhiteSpace(assignee))
        {
            return null;
        }

        var trimmed = assignee.Trim();
        return trimmed.Length <= AssigneeMaxLength
            ? trimmed
            : throw new ArgumentException($"Assignee may be at most {AssigneeMaxLength} characters.", nameof(assignee));
    }

    private static string BuildReassignNote(
        string? nextAssignee,
        FormQueryOwnerRole previousRole,
        FormQueryOwnerRole nextRole)
    {
        var roleWire = nextRole switch
        {
            FormQueryOwnerRole.Site => "site",
            FormQueryOwnerRole.Monitor => "monitor",
            FormQueryOwnerRole.DataManager => "data_manager",
            _ => nextRole.ToString().ToLowerInvariant(),
        };

        if (nextAssignee is not null)
        {
            return previousRole != nextRole
                ? $"Reassigned to {nextAssignee} ({roleWire})."
                : $"Reassigned to {nextAssignee}.";
        }

        return previousRole != nextRole
            ? $"Cleared assignee and set owner role to {roleWire}."
            : "Cleared query assignee.";
    }
}
