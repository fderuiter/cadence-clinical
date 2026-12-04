using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Time;

namespace Cadence.Products.Folio.Ecrf.Domain;

/// <summary>
/// Bitemporal data query aggregate about one revision of one eCRF value (<c>PRD-QRY-001</c>, <c>PRD-QRY-002</c>).
/// Tracks origin (<c>manual</c> | <c>system</c>), ownership (<c>site</c> | <c>monitor</c> | <c>data_manager</c>),
/// optional assignee, priority, 14-day SLA due date, escalation, separation of duties on closure, append-only
/// bitemporal state intervals (<c>K-TIME-1</c>/<c>K-TIME-2</c>), and insert-only messages (<c>KA001</c>).
/// </summary>
[DerivedObject]
public sealed partial class FormQuery : AggregateRoot<FormQueryId>
{
    /// <summary>Calendar days from entering or reopening <see cref="FormQueryStatus.Open"/> until escalation.</summary>
    public const int OpenSlaDays = 14;

    /// <summary>Maximum length of an optional assignee identifier.</summary>
    public const int AssigneeMaxLength = 256;

    private readonly List<FormQueryPeriod> _periods = [];
    private readonly List<FormQueryMessageRecord> _messageRecords = [];

    private FormQuery()
    {
    }

    private FormQuery(
        FormQueryId id,
        TenantId tenantId,
        CollectionInstanceId formId,
        EnrollmentId enrollmentId,
        string itemId,
        ObservationId observationId,
        int revision,
        FormQueryOrigin origin)
        : base(id)
    {
        TenantId = tenantId;
        FormId = formId;
        EnrollmentId = enrollmentId;
        ItemId = itemId;
        ObservationId = observationId;
        Revision = revision;
        Origin = origin;
    }

    /// <summary>The tenant.</summary>
    public TenantId TenantId { get; private set; }

    /// <summary>The form the queried value belongs to.</summary>
    public CollectionInstanceId FormId { get; private set; }

    /// <summary>The enrollment the form is for; every query command is authorized against it.</summary>
    public EnrollmentId EnrollmentId { get; private set; }

    /// <summary>The CollectionSpec item whose value is queried.</summary>
    public string ItemId { get; private set; } = string.Empty;

    /// <summary>The kernel observation holding the value.</summary>
    public ObservationId ObservationId { get; private set; }

    /// <summary>The revision of the value questioned when the query was raised.</summary>
    public int Revision { get; private set; }

    /// <summary>How the query originated (<c>manual</c> or <c>system</c>).</summary>
    public FormQueryOrigin Origin { get; private set; }

    /// <summary>Where the query currently is in its workflow.</summary>
    public FormQueryStatus Status { get; private set; }

    /// <summary>Role currently responsible for acting on the query.</summary>
    public FormQueryOwnerRole OwnerRole { get; private set; }

    /// <summary>Optional specific assignee identifier.</summary>
    public string? Assignee { get; private set; }

    /// <summary>Current query priority.</summary>
    public FormQueryPriority Priority { get; private set; }

    /// <summary>When the query was initially opened.</summary>
    public DateTimeOffset OpenedAt { get; private set; }

    /// <summary>When the query entered its current <see cref="Status"/>.</summary>
    public DateTimeOffset StatusSince { get; private set; }

    /// <summary>14 calendar days from <see cref="StatusSince"/> while <see cref="FormQueryStatus.Open"/>; null otherwise.</summary>
    public DateTimeOffset? DueAt { get; private set; }

    /// <summary>When the query escalated past its 14-day SLA during the current open window, if escalated.</summary>
    public DateTimeOffset? EscalatedAt { get; private set; }

    /// <summary>Actor who provided the active answer when <see cref="FormQueryStatus.Answered"/>.</summary>
    public string? LastAnsweredBy { get; private set; }

    /// <summary>The kernel <c>Queried</c> assertion that stands for the query while it is open or answered.</summary>
    public AssertionId KernelQueryId { get; private set; }

    /// <summary>The kernel <c>QueryAnswered</c> assertion while the query is answered and the answer stands.</summary>
    public AssertionId? KernelAnswerId { get; private set; }

    /// <summary>Every bitemporal state row of this query, including superseded intervals.</summary>
    public IReadOnlyList<FormQueryPeriod> Periods => _periods;

    /// <summary>Insert-only persisted conversation message rows.</summary>
    public IReadOnlyList<FormQueryMessageRecord> MessageRecords => _messageRecords;

    /// <summary>What happened to the query, oldest first.</summary>
    public IReadOnlyList<FormQueryMessage> Messages =>
        [.. _messageRecords.OrderBy(m => m.Sequence).Select(m => m.ToMessage())];

    /// <summary>
    /// Raises a query about revision <paramref name="revision"/> of an observation, as the kernel assertion
    /// <paramref name="kernelQueryId"/>.
    /// </summary>
    public static (FormQuery Query, KernelAssertionStep Step) Raise(
        FormQueryId id,
        TenantId tenantId,
        CollectionInstanceId formId,
        EnrollmentId enrollmentId,
        string itemId,
        ObservationId observationId,
        int revision,
        string text,
        AssertionId kernelQueryId,
        string by,
        DateTimeOffset at,
        string reasonForChange = "",
        FormQueryOrigin origin = FormQueryOrigin.Manual,
        FormQueryOwnerRole ownerRole = FormQueryOwnerRole.Site,
        FormQueryPriority priority = FormQueryPriority.Normal,
        string? assignee = null)
    {
        if (id.IsEmpty || tenantId.IsEmpty || formId.IsEmpty || enrollmentId.IsEmpty || observationId.IsEmpty || kernelQueryId.IsEmpty
            || string.IsNullOrWhiteSpace(itemId) || revision < 1 || !Enum.IsDefined(origin) || !Enum.IsDefined(ownerRole) || !Enum.IsDefined(priority))
        {
            throw new ArgumentException("A query names its form, enrollment, item, observation, a revision from 1 and its kernel assertion.");
        }

        var recordedAt = KernelTimestamps.ToStoredPrecision(at);
        var normalizedAssignee = NormalizeAssignee(assignee);
        var trimmed = Text(text);
        var normalizedReason = NormalizeReason(reasonForChange, trimmed);
        var dueAt = recordedAt.AddDays(OpenSlaDays);

        var query = new FormQuery(id, tenantId, formId, enrollmentId, itemId.Trim(), observationId, revision, origin)
        {
            Status = FormQueryStatus.Open,
            OwnerRole = ownerRole,
            Assignee = normalizedAssignee,
            Priority = priority,
            OpenedAt = recordedAt,
            StatusSince = recordedAt,
            DueAt = dueAt,
            EscalatedAt = null,
            LastAnsweredBy = null,
            KernelQueryId = kernelQueryId,
            KernelAnswerId = null,
        };

        query.AppendPeriod(recordedAt, recordedAt, by, normalizedReason);
        query.AppendMessage(FormQueryMessageKind.Raised, trimmed, by, normalizedReason, recordedAt);
        return (query, new KernelAssertionStep(KernelAssertionStepKind.Raise, kernelQueryId, null, trimmed));
    }

    /// <summary>True when <paramref name="text"/> is non-empty and fits a kernel assertion.</summary>
    public static bool IsText(string? text) => !string.IsNullOrWhiteSpace(text) && text.Trim().Length <= AssertionText.MaxLength;

    /// <summary>The site answers an open query (explicitly or via value edit), moving ownership to <see cref="FormQueryOwnerRole.Monitor"/>.</summary>
    /// <returns>The kernel step, or null when the query is not open.</returns>
    public KernelAssertionStep? Answer(
        string text,
        AssertionId answerId,
        string by,
        DateTimeOffset at,
        string reasonForChange = "",
        string? assignee = null)
    {
        if (Status != FormQueryStatus.Open)
        {
            return null;
        }

        var trimmed = Text(text);
        var normalizedReason = NormalizeReason(reasonForChange, trimmed);
        var replacementAssignee = NormalizeAssignee(assignee);
        var previousOwnerRole = OwnerRole;
        var recordedAt = NextInstant(at);

        SupersedeCurrent(recordedAt);
        Status = FormQueryStatus.Answered;
        OwnerRole = FormQueryOwnerRole.Monitor;
        if (replacementAssignee is not null)
        {
            Assignee = replacementAssignee;
        }
        else if (previousOwnerRole != OwnerRole)
        {
            Assignee = null;
        }

        StatusSince = recordedAt;
        DueAt = null;
        EscalatedAt = null;
        LastAnsweredBy = by;
        KernelAnswerId = answerId;

        AppendPeriod(recordedAt, recordedAt, by, normalizedReason);
        AppendMessage(FormQueryMessageKind.Answered, trimmed, by, normalizedReason, recordedAt);
        return new KernelAssertionStep(KernelAssertionStepKind.Answer, answerId, KernelQueryId, trimmed);
    }

    /// <summary>
    /// The monitor reopens an answered or closed query, returning ownership to <see cref="FormQueryOwnerRole.Site"/>
    /// with a fresh 14-day SLA window.
    /// </summary>
    /// <returns>The kernel step, or null when the query is open or cancelled.</returns>
    public KernelAssertionStep? Reopen(
        string text,
        AssertionId kernelId,
        string by,
        DateTimeOffset at,
        string reasonForChange = "",
        string? assignee = null)
    {
        KernelAssertionStep step;
        var trimmed = Text(text);
        var normalizedReason = NormalizeReason(reasonForChange, trimmed);
        var replacementAssignee = NormalizeAssignee(assignee);
        var previousOwnerRole = OwnerRole;
        switch (Status)
        {
            case FormQueryStatus.Answered:
                step = new KernelAssertionStep(KernelAssertionStepKind.Retract, kernelId, KernelAnswerId, null);
                break;
            case FormQueryStatus.Closed:
                step = new KernelAssertionStep(KernelAssertionStepKind.Raise, kernelId, null, trimmed);
                break;
            default:
                return null;
        }

        var recordedAt = NextInstant(at);
        SupersedeCurrent(recordedAt);
        if (Status == FormQueryStatus.Closed)
        {
            KernelQueryId = kernelId;
        }

        Status = FormQueryStatus.Open;
        OwnerRole = FormQueryOwnerRole.Site;
        if (replacementAssignee is not null)
        {
            Assignee = replacementAssignee;
        }
        else if (previousOwnerRole != OwnerRole)
        {
            Assignee = null;
        }

        StatusSince = recordedAt;
        DueAt = recordedAt.AddDays(OpenSlaDays);
        EscalatedAt = null;
        LastAnsweredBy = null;
        KernelAnswerId = null;

        AppendPeriod(recordedAt, recordedAt, by, normalizedReason);
        AppendMessage(FormQueryMessageKind.Reopened, trimmed, by, normalizedReason, recordedAt);
        return step;
    }

    /// <summary>
    /// Reassigns an <see cref="FormQueryStatus.Open"/> or <see cref="FormQueryStatus.Answered"/> query to a new
    /// <paramref name="assignee"/> (or clears the assignee when null/empty) and optional <paramref name="ownerRole"/>,
    /// recording both a bitemporal <see cref="FormQueryPeriod"/> and an insert-only <see cref="FormQueryMessageRecord"/>.
    /// </summary>
    public bool Reassign(
        string? assignee,
        FormQueryOwnerRole? ownerRole,
        string by,
        DateTimeOffset at,
        string reasonForChange,
        string? note = null)
    {
        if (Status is not (FormQueryStatus.Open or FormQueryStatus.Answered))
        {
            return false;
        }

        if (ownerRole is { } role && !Enum.IsDefined(role))
        {
            throw new ArgumentException("Owner role is not valid.", nameof(ownerRole));
        }

        if (string.IsNullOrWhiteSpace(reasonForChange))
        {
            throw new ArgumentException("Reason for change is required when reassigning a query.", nameof(reasonForChange));
        }

        var nextAssignee = NormalizeAssignee(assignee);
        var previousOwnerRole = OwnerRole;
        var nextOwnerRole = ownerRole ?? OwnerRole;
        var normalizedReason = reasonForChange.Trim();
        var messageText = !string.IsNullOrWhiteSpace(note)
            ? Text(note)
            : BuildReassignNote(nextAssignee, previousOwnerRole, nextOwnerRole);
        var recordedAt = NextInstant(at);

        SupersedeCurrent(recordedAt);
        OwnerRole = nextOwnerRole;
        Assignee = nextAssignee;

        AppendPeriod(recordedAt, recordedAt, by, normalizedReason);
        AppendMessage(FormQueryMessageKind.Reassigned, messageText, by, normalizedReason, recordedAt);
        return true;
    }
}
