using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Api;

/// <summary>Body of <c>POST /observations</c>.</summary>
/// <param name="ObservationId">The new observation's id; the kernel assigns one when absent. Retrying with the same idempotency key must send the same id.</param>
/// <param name="EnrollmentRef">The enrollment the fact is about, as a NodeRef.</param>
/// <param name="Concept">What the value means, as <c>&lt;concept id&gt;@&lt;version&gt;</c>.</param>
/// <param name="Value">The value as entered, typed by its <c>type</c> member (ADR-2623).</param>
/// <param name="ObservedAt">When the fact held in the trial world.</param>
/// <param name="ObservedTimeZone">Optional IANA timezone identifier where the fact was observed (e.g. <c>America/New_York</c>).</param>
/// <param name="EncounterRef">Optional clinical encounter NodeRef (<c>encounter:&lt;uuid&gt;</c>) to link this observation to.</param>
/// <param name="ParentGroupRef">Optional parent observation group NodeRef (<c>observation:&lt;uuid&gt;</c>).</param>
/// <param name="ParticipantRef">Optional submitted participant NodeRef; reconciled against the encounter's authoritative patient when <paramref name="EncounterRef"/> is set.</param>
public sealed record KernelRecordObservationRequest(
    Guid? ObservationId,
    string EnrollmentRef,
    string Concept,
    ObservationValue? Value,
    DateTimeOffset ObservedAt,
    string? ObservedTimeZone = null,
    string? EncounterRef = null,
    string? ParentGroupRef = null,
    string? ParticipantRef = null);

/// <summary>Body of <c>POST /observations/{ref}/corrections</c>.</summary>
/// <param name="EnrollmentRef">The observation's enrollment, as a NodeRef; the correction is authorized against it.</param>
/// <param name="Value">The corrected value.</param>
/// <param name="ExpectedVersion">The observation version the corrector saw; another version is refused with 409.</param>
public sealed record KernelCorrectObservationRequest(string EnrollmentRef, ObservationValue? Value, long ExpectedVersion);

/// <summary>Body of <c>POST /observations/{ref}/verifications</c>.</summary>
/// <param name="EnrollmentRef">The observation's enrollment, as a NodeRef; the verification is authorized against it.</param>
/// <param name="Revision">The current revision of the observation being verified against source.</param>
/// <param name="AssertionId">The new assertion's id; the kernel assigns one when absent.</param>
public sealed record KernelVerifyObservationRequest(string EnrollmentRef, int Revision, Guid? AssertionId = null);

/// <summary>Body of <c>POST /observations/{ref}/reviews</c>.</summary>
/// <param name="EnrollmentRef">The observation's enrollment, as a NodeRef; the review is authorized against it.</param>
/// <param name="Revision">The current revision of the observation receiving medical or source data review.</param>
/// <param name="AssertionId">The new assertion's id; the kernel assigns one when absent.</param>
public sealed record KernelReviewObservationRequest(string EnrollmentRef, int Revision, Guid? AssertionId = null);

/// <summary>Body of <c>POST /assertions/{ref}/retraction</c>.</summary>
/// <param name="EnrollmentRef">The assertion's enrollment, as a NodeRef; the retraction is authorized against it.</param>
/// <param name="AssertionId">The retracting assertion's id; the kernel assigns one when absent.</param>
public sealed record KernelRetractAssertionRequest(string EnrollmentRef, Guid? AssertionId = null);

/// <summary>An assertion after a verification or retraction command.</summary>
/// <param name="Ref">The recorded assertion, as a NodeRef.</param>
/// <param name="Kind">The assertion kind (<c>Verified</c> or the retracted assertion's kind).</param>
/// <param name="Target">What the assertion targets, as a NodeRef.</param>
/// <param name="Revision">The observation revision judged, when applicable.</param>
/// <param name="Retracts">The assertion retracted, as a NodeRef, when this assertion is a retraction.</param>
/// <param name="AssertedAt">When the assertion was recorded.</param>
/// <param name="AssertedBy">Who recorded the assertion.</param>
public sealed record KernelAssertionStateResponse(
    string Ref,
    string Kind,
    string Target,
    int? Revision,
    string? Retracts,
    DateTimeOffset AssertedAt,
    string AssertedBy)
{
    internal static KernelAssertionStateResponse From(AssertionState state) =>
        new(
            NodeRef.For(state.AssertionId).ToString(),
            state.Kind.ToString(),
            state.Target.ToString(),
            state.Revision,
            state.Retracts is { } retracts ? NodeRef.For(retracts).ToString() : null,
            state.AssertedAt,
            state.AssertedBy);
}

/// <summary>An observation's value after a command.</summary>
/// <param name="Ref">The observation, as a NodeRef at its new version.</param>
/// <param name="EnrollmentRef">Its enrollment.</param>
/// <param name="Value">The current value.</param>
/// <param name="Version">The version to name as expected in the next correction.</param>
/// <param name="Revision">The number of the revision holding the value.</param>
/// <param name="IsGroup">True when this observation is a valueless parent group container.</param>
/// <param name="ParentGroupRef">Parent observation group NodeRef, when this observation belongs to a group.</param>
/// <param name="EncounterRef">Linked clinical encounter NodeRef, when associated with an encounter.</param>
/// <param name="ParticipantRef">Authoritative participant NodeRef for this observation.</param>
public sealed record KernelObservationStateResponse(
    string Ref,
    string EnrollmentRef,
    ObservationValue Value,
    long Version,
    int Revision,
    bool IsGroup = false,
    string? ParentGroupRef = null,
    string? EncounterRef = null,
    string? ParticipantRef = null)
{
    internal static KernelObservationStateResponse From(ObservationState state) =>
        new(
            NodeRef.For(state.ObservationId, state.Version).ToString(),
            NodeRef.For(state.EnrollmentId).ToString(),
            state.Value,
            state.Version,
            state.Revision,
            state.IsGroup,
            state.ParentGroupId is { } parent ? NodeRef.For(parent).ToString() : null,
            state.EncounterId is { } enc ? NodeRef.For(enc).ToString() : null,
            NodeRef.For(state.ParticipantId).ToString());
}

/// <summary>An observation with its correction history, the locks covering it, the assertions about it and its audit trail.</summary>
/// <param name="Ref">The observation, as a NodeRef.</param>
/// <param name="EnrollmentRef">Its enrollment.</param>
/// <param name="Concept">What it means, as <c>&lt;concept id&gt;@&lt;version&gt;</c>.</param>
/// <param name="Value">The current value.</param>
/// <param name="ObservedAt">When the fact held in the trial world.</param>
/// <param name="Version">The version a correction names as expected.</param>
/// <param name="Locks">The locks in force at its study, study site, enrollment or itself, widest scope first (ADR-2621); empty when none covers it.</param>
/// <param name="Revisions">Every revision, oldest first.</param>
/// <param name="Assertions">Verifications, queries and answers about it, retracted ones included, oldest first.</param>
/// <param name="Audit">The kernel audit-chain entries about the observation and its covering assertions, oldest first.</param>
/// <param name="FormRef">Owning collection instance NodeRef when the observation belongs to an eCRF form.</param>
/// <param name="ItemId">Owning collection item identifier when the observation belongs to an eCRF form.</param>
/// <param name="ExpectedValueKind">Expected value kind declared by the owning collection item.</param>
/// <param name="ExpectedUnit">Expected UCUM unit declared by the owning collection item.</param>
/// <param name="ExpectedCodeSystemVersionId">Expected code-system version declared by the owning collection item.</param>
/// <param name="ExpectedCodelist">Expected codelist group code declared by the owning collection item.</param>
/// <param name="ExpectedCodelistOptions">Hydrated codelist options declared by the owning collection item.</param>
/// <param name="SdvRequired">Whether source data verification is required before hard lock.</param>
/// <param name="MedicalReviewRequired">Whether medical review is required before hard lock.</param>
/// <param name="ObservedOffsetMinutes">Original UTC offset in minutes captured when the observation was recorded, when known.</param>
/// <param name="ObservedTimeZone">Validated IANA timezone identifier captured when the observation was recorded, when known.</param>
/// <param name="IsGroup">True when this observation is a valueless parent group container.</param>
/// <param name="ParentGroupRef">Parent observation group NodeRef, when this observation belongs to a group.</param>
/// <param name="EncounterRef">Linked clinical encounter NodeRef, when associated with an encounter.</param>
/// <param name="AsOfRevision">Anchored revision number when queried via <c>@N</c>, or null for current state.</param>
/// <param name="Encounter">Summary of the linked clinical encounter, when associated with an encounter.</param>
public sealed record KernelObservationResponse(
    string Ref,
    string EnrollmentRef,
    string Concept,
    ObservationValue Value,
    DateTimeOffset ObservedAt,
    long Version,
    IReadOnlyList<LockView> Locks,
    IReadOnlyList<ObservationRevisionView> Revisions,
    IReadOnlyList<AssertionView> Assertions,
    IReadOnlyList<ObservationAuditView> Audit,
    string? FormRef = null,
    string? ItemId = null,
    string? ExpectedValueKind = null,
    string? ExpectedUnit = null,
    Guid? ExpectedCodeSystemVersionId = null,
    string? ExpectedCodelist = null,
    IReadOnlyList<CodelistOptionView>? ExpectedCodelistOptions = null,
    bool SdvRequired = true,
    bool MedicalReviewRequired = false,
    short? ObservedOffsetMinutes = null,
    string? ObservedTimeZone = null,
    bool IsGroup = false,
    string? ParentGroupRef = null,
    string? EncounterRef = null,
    int? AsOfRevision = null,
    KernelObservationEncounterSummaryResponse? Encounter = null)
{
    internal static KernelObservationResponse From(ObservationRecord record) =>
        new(
            NodeRef.For(record.ObservationId).ToString(),
            NodeRef.For(record.EnrollmentId).ToString(),
            record.Concept.ToString(),
            record.Value,
            record.ObservedAt,
            record.Version,
            record.Locks.ToList(),
            record.Revisions.ToList(),
            record.Assertions.ToList(),
            record.Audit.ToList(),
            record.CollectionInstanceId is { } formId ? NodeRef.For(formId).ToString() : null,
            record.ItemId,
            record.ExpectedValueKind?.ToString(),
            record.ExpectedUnit,
            record.ExpectedCodeSystemVersionId?.Value,
            record.ExpectedCodelist,
            record.ExpectedCodelistOptions?.ToList(),
            record.SdvRequired,
            record.MedicalReviewRequired,
            record.ObservedAtOffsetMinutes,
            record.ObservedAtTimeZone,
            record.IsGroup,
            record.ParentGroupId is { } parentId ? NodeRef.For(parentId).ToString() : null,
            record.EncounterId is { } encounterId ? NodeRef.For(encounterId).ToString() : null,
            record.AsOfRevision,
            record.Encounter is { } encounter ? KernelObservationEncounterSummaryResponse.From(encounter) : null);
}

/// <summary>Body of <c>POST /observations/groups</c>.</summary>
public sealed record KernelRecordObservationGroupRequest(
    Guid? GroupObservationId,
    string EnrollmentRef,
    string Concept,
    DateTimeOffset ObservedAt,
    IReadOnlyList<KernelObservationGroupMemberRequest> Members,
    string? ObservedTimeZone = null,
    string? ParentGroupRef = null,
    string? EncounterRef = null,
    string? ParticipantRef = null);

/// <summary>One child member or nested child group in <c>POST /observations/groups</c>.</summary>
public sealed record KernelObservationGroupMemberRequest(
    Guid? ObservationId,
    string Concept,
    ObservationValue? Value = null,
    DateTimeOffset? ObservedAt = null,
    string? ObservedTimeZone = null,
    bool IsGroup = false,
    string? ParentGroupRef = null,
    IReadOnlyList<KernelObservationGroupMemberRequest>? Members = null);

/// <summary>Result of <c>POST /observations/groups</c>.</summary>
public sealed record KernelObservationGroupStateResponse(
    KernelObservationStateResponse Group,
    IReadOnlyList<KernelObservationStateResponse> Members)
{
    internal static KernelObservationGroupStateResponse From(ObservationGroupState state) =>
        new(
            KernelObservationStateResponse.From(state.Group),
            state.Members.Select(KernelObservationStateResponse.From).ToList());
}

/// <summary>Clinical encounter summary attached to an observation or encounter-observations response.</summary>
public sealed record KernelObservationEncounterSummaryResponse(
    string EncounterRef,
    string ParticipantRef,
    string EncounterType,
    DateTimeOffset OccurredAt)
{
    internal static KernelObservationEncounterSummaryResponse From(ObservationEncounterSummary summary) =>
        new(
            NodeRef.For(summary.EncounterId).ToString(),
            NodeRef.For(summary.ParticipantId).ToString(),
            summary.EncounterType,
            summary.OccurredAt);
}

/// <summary>One descendant member returned by <c>GET /observations/{ref}/members</c>.</summary>
public sealed record KernelObservationGroupMemberResponse(
    string Ref,
    string ParentGroupRef,
    string EnrollmentRef,
    string ParticipantRef,
    string Concept,
    ObservationValue Value,
    DateTimeOffset ObservedAt,
    long Version,
    int Revision,
    bool IsGroup,
    int Depth,
    short? ObservedOffsetMinutes = null,
    string? ObservedTimeZone = null)
{
    internal static KernelObservationGroupMemberResponse From(ObservationGroupMemberView member) =>
        new(
            NodeRef.For(member.ObservationId).ToString(),
            NodeRef.For(member.ParentGroupId).ToString(),
            NodeRef.For(member.EnrollmentId).ToString(),
            NodeRef.For(member.ParticipantId).ToString(),
            member.Concept.ToString(),
            member.Value,
            member.ObservedAt,
            member.Version,
            member.Revision,
            member.IsGroup,
            member.Depth,
            member.ObservedAtOffsetMinutes,
            member.ObservedAtTimeZone);
}

/// <summary>Response of <c>GET /observations/{ref}/members</c>.</summary>
public sealed record KernelObservationGroupMembersResponse(
    string GroupRef,
    IReadOnlyList<KernelObservationGroupMemberResponse> Members);

/// <summary>Response of <c>GET /observations/{ref}/history</c>.</summary>
public sealed record KernelObservationHistoryResponse(
    string Ref,
    string EnrollmentRef,
    long CurrentVersion,
    int AsOfRevision,
    IReadOnlyList<ObservationRevisionView> Revisions);

/// <summary>One observation item returned by <c>GET /encounters/{encounterRef}/observations</c>.</summary>
public sealed record KernelEncounterObservationItemResponse(
    string? Ref,
    string EnrollmentRef,
    string ParticipantRef,
    string Concept,
    ObservationValue Value,
    DateTimeOffset ObservedAt,
    long Version,
    int Revision,
    bool IsGroup,
    string? ParentGroupRef,
    short? ObservedOffsetMinutes = null,
    string? ObservedTimeZone = null)
{
    internal static KernelEncounterObservationItemResponse From(EncounterObservationSummaryView item) =>
        new(
            item.ObservationId.IsEmpty ? null : NodeRef.For(item.ObservationId).ToString(),
            NodeRef.For(item.EnrollmentId).ToString(),
            NodeRef.For(item.ParticipantId).ToString(),
            item.Concept.ToString(),
            item.Value,
            item.ObservedAt,
            item.Version,
            item.Revision,
            item.IsGroup,
            item.ParentGroupId is { } parent ? NodeRef.For(parent).ToString() : null,
            item.ObservedAtOffsetMinutes,
            item.ObservedAtTimeZone);
}

/// <summary>Response of <c>GET /encounters/{encounterRef}/observations</c>.</summary>
public sealed record KernelEncounterObservationsResponse(
    KernelObservationEncounterSummaryResponse Encounter,
    IReadOnlyList<KernelEncounterObservationItemResponse> Items,
    int TotalCount);
