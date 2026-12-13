using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Governance;

/// <summary>Scope at which a legal hold applies within a tenant (<c>PLAT-FEAT-703</c> Req 8).</summary>
public enum LegalHoldScope
{
    /// <summary>Applies to all regulated records, subjects, and copies within the tenant.</summary>
    Tenant = 0,

    /// <summary>Applies to a specific clinical study (synchronized with <c>kernel.studies.legal_hold_active</c>).</summary>
    Study = 1,

    /// <summary>Applies to a specific subject (participant or person identifier).</summary>
    Subject = 2,

    /// <summary>Applies to a specific record class (e.g. <c>ConsumedSignatureToken</c>, <c>AuditEntry</c>).</summary>
    RecordClass = 3,
}

/// <summary>Immutable lifecycle event status recorded in <c>kernel.legal_holds</c>.</summary>
public enum LegalHoldStatus
{
    /// <summary>The hold is active and blocks disposition.</summary>
    Active = 0,

    /// <summary>The hold has been explicitly released by an authorized custodian.</summary>
    Released = 1,
}

/// <summary>Fail-closed decision returned by <see cref="ILegalHoldGuard"/>.</summary>
public enum LegalHoldDecision
{
    /// <summary>Hold state was positively confirmed clear; eligible non-regulated disposition may proceed.</summary>
    Clear = 0,

    /// <summary>One or more active legal holds block the requested disposition.</summary>
    BlockedActive = 1,

    /// <summary>Hold state could not be positively confirmed; fail-closed refusal blocks disposition.</summary>
    BlockedUnconfirmed = 2,
}

/// <summary>Immutable legal-hold record materialized from <c>kernel.legal_holds</c> history.</summary>
public sealed record LegalHoldRecord(
    Guid HoldId,
    TenantId TenantId,
    LegalHoldScope Scope,
    string ScopeKey,
    LegalHoldStatus Status,
    string Reason,
    string PlacedBy,
    DateTimeOffset PlacedAtUtc,
    string? ReleasedBy = null,
    DateTimeOffset? ReleasedAtUtc = null,
    string? ReleaseReason = null);

/// <summary>Input for fail-closed <see cref="ILegalHoldGuard.EvaluateAsync"/> checks.</summary>
public sealed record LegalHoldCheckRequest(
    TenantId TenantId,
    LegalHoldScope Scope,
    string ScopeKey,
    string Operation,
    string? RecordClass = null,
    StudyId? StudyId = null,
    ParticipantId? ParticipantId = null,
    PersonId? PersonId = null);

/// <summary>Outcome of evaluating legal holds across <c>kernel.studies.legal_hold_active</c> and <c>kernel.legal_holds</c>.</summary>
public sealed record LegalHoldEvaluation(
    LegalHoldDecision Decision,
    string Reason,
    IReadOnlyList<Guid> BlockingHoldIds,
    IReadOnlyList<StudyId> BlockingStudyIds,
    bool HoldStateConfirmed)
{
    /// <summary>True whenever disposition must be blocked (active hold or unconfirmed hold state).</summary>
    public bool IsBlocked => Decision != LegalHoldDecision.Clear;

    /// <summary>Creates a confirmed clear evaluation.</summary>
    public static LegalHoldEvaluation Clear(string reason = "Confirmed no active legal holds.") =>
        new(LegalHoldDecision.Clear, reason, [], [], true);

    /// <summary>Creates an active-hold refusal evaluation.</summary>
    public static LegalHoldEvaluation BlockedActive(
        string reason,
        IReadOnlyList<Guid> blockingHoldIds,
        IReadOnlyList<StudyId> blockingStudyIds) =>
        new(LegalHoldDecision.BlockedActive, reason, blockingHoldIds, blockingStudyIds, true);

    /// <summary>Creates a fail-closed unconfirmed-hold refusal evaluation.</summary>
    public static LegalHoldEvaluation BlockedUnconfirmed(string reason) =>
        new(LegalHoldDecision.BlockedUnconfirmed, reason, [], [], false);
}

/// <summary>Immutable disposition decision retained in <c>kernel.disposition_decisions</c> (<c>PLAT-FEAT-703</c> Req 8).</summary>
public sealed record DispositionDecisionRecord(
    Guid DecisionId,
    TenantId TenantId,
    LegalHoldScope Scope,
    string ScopeKey,
    string RecordClass,
    string Operation,
    LegalHoldDecision Decision,
    string Reason,
    string ActorId,
    DateTimeOffset DecidedAtUtc,
    string? HoldSummaryJson = null);

/// <summary>
/// Unified fail-closed legal-hold guard composing <c>kernel.studies.legal_hold_active</c> and
/// <c>kernel.legal_holds</c> strictly within the <c>kernel</c> schema (<c>PLAT-FEAT-703</c> Req 8).
/// </summary>
public interface ILegalHoldGuard
{
    /// <summary>Evaluates whether an active or unconfirmed legal hold blocks the requested disposition.</summary>
    Task<LegalHoldEvaluation> EvaluateAsync(LegalHoldCheckRequest request, CancellationToken cancellationToken = default);

    /// <summary>Persists an immutable <see cref="DispositionDecisionRecord"/> in <c>kernel.disposition_decisions</c>.</summary>
    /// <exception cref="DispositionDecisionAlreadyRecordedException">
    /// A decision with the same <see cref="DispositionDecisionRecord.DecisionId"/> is already retained. Callers that
    /// derive the identifier from a single-use authorization rely on this to refuse a second use atomically.
    /// </exception>
    Task<DispositionDecisionRecord> RecordDispositionDecisionAsync(
        DispositionDecisionRecord record,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Thrown by <see cref="ILegalHoldGuard.RecordDispositionDecisionAsync"/> when a decision with the same identifier is
/// already retained in <c>kernel.disposition_decisions</c>. Nothing is written when it is thrown.
/// </summary>
public sealed class DispositionDecisionAlreadyRecordedException(Guid decisionId, Exception? innerException = null)
    : InvalidOperationException($"Disposition decision {decisionId:D} is already recorded.", innerException)
{
    /// <summary>Identifier of the decision that is already retained.</summary>
    public Guid DecisionId { get; } = decisionId;
}

/// <summary>Read and write registry for <c>kernel.legal_holds</c> and <c>kernel.disposition_decisions</c>.</summary>
public interface ILegalHoldRegistry
{
    /// <summary>Lists currently active legal holds for <paramref name="tenant"/>.</summary>
    Task<IReadOnlyList<LegalHoldRecord>> ListActiveAsync(TenantId tenant, CancellationToken cancellationToken = default);

    /// <summary>Lists full immutable legal-hold history for <paramref name="tenant"/>.</summary>
    Task<IReadOnlyList<LegalHoldRecord>> ListHistoryAsync(
        TenantId tenant,
        LegalHoldScope? scope = null,
        string? scopeKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>Lists retained disposition decisions for <paramref name="tenant"/>.</summary>
    Task<IReadOnlyList<DispositionDecisionRecord>> ListDispositionDecisionsAsync(
        TenantId tenant,
        CancellationToken cancellationToken = default);

    /// <summary>Records an insert-only active legal-hold row in <c>kernel.legal_holds</c>.</summary>
    Task<LegalHoldRecord> RecordPlacedAsync(LegalHoldRecord record, CancellationToken cancellationToken = default);

    /// <summary>Records an insert-only release event row in <c>kernel.legal_holds</c> for an active hold.</summary>
    Task<LegalHoldRecord?> RecordReleasedAsync(
        TenantId tenant,
        Guid holdId,
        string releasedBy,
        DateTimeOffset releasedAtUtc,
        string releaseReason,
        CancellationToken cancellationToken = default);

    /// <summary>Returns true if any other active study-scoped hold remains for <paramref name="studyId"/>.</summary>
    Task<bool> HasOtherActiveStudyHoldAsync(
        TenantId tenant,
        StudyId studyId,
        Guid excludingHoldId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Marks an entity as an explicitly eligible non-regulated copy that <c>GxPAuditInterceptor</c> may physically delete
/// only after an approved, hold-cleared <see cref="ILegalHoldGuard"/> evaluation with a retained
/// <see cref="DispositionDecisionRecord"/> (<c>PLAT-FEAT-703</c> Req 8).
/// </summary>
/// <remarks>
/// By default, <c>GxPDeletionDispositionGuard</c> resolves the owning <c>StudyId</c> and/or <c>ParticipantId</c> from
/// the entity (using <see cref="StudyIdProperty"/>/<see cref="ParticipantIdProperty"/> or conventional <c>StudyId</c>,
/// <c>ParticipantId</c>, <c>SubjectId</c> properties) and fails closed if neither can be resolved, ensuring study-level
/// holds (<c>kernel.studies.legal_hold_active</c>) and subject holds are always enforced. Set
/// <see cref="IsTenantScopedOnly"/> to <c>true</c> only for non-study/non-subject tenant-wide operational copies.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class EligibleNonRegulatedCopyAttribute(string recordClass) : Attribute
{
    /// <summary>Record class name evaluated against <see cref="ILegalHoldGuard"/>.</summary>
    public string RecordClass { get; } = string.IsNullOrWhiteSpace(recordClass)
        ? throw new ArgumentException("Record class is required.", nameof(recordClass))
        : recordClass.Trim();

    /// <summary>Optional property name on the entity holding its owning study identifier (<c>Guid</c>, <c>StudyId</c>, or string).</summary>
    public string? StudyIdProperty { get; init; }

    /// <summary>Optional property name on the entity holding its owning participant/subject identifier (<c>Guid</c>, <c>ParticipantId</c>, or string).</summary>
    public string? ParticipantIdProperty { get; init; }

    /// <summary>Optional property name on the entity holding its owning person identifier (<c>Guid</c>, <c>PersonId</c>, or string).</summary>
    public string? PersonIdProperty { get; init; }

    /// <summary>
    /// Explicit opt-in for copies that have no owning study, participant, or person. When <c>false</c> (the default),
    /// <c>GxPDeletionDispositionGuard</c> fails closed if none of <c>StudyId</c>, <c>ParticipantId</c>, or <c>PersonId</c> can be resolved.
    /// </summary>
    public bool IsTenantScopedOnly { get; init; }
}
