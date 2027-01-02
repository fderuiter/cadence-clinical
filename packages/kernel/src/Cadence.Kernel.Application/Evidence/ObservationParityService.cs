using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>Capabilities for <c>bc-09</c> observation amendment, group withdrawal, and filtered counts.</summary>
public static class ObservationParityCapabilities
{
    public const string CorrectObservation = "observation.correct";
    public const string WithdrawObservation = "observation.withdraw";
    public const string ReadObservation = "observation.read";
}

/// <summary>Kernel errors for <c>WORK-FEAT-757</c>, <c>WORK-FEAT-759</c>, and <c>WORK-FEAT-760</c>.</summary>
public static class ObservationParityErrors
{
    public static readonly KernelError Unauthorized =
        new("K.Observation.Unauthorized", 403, "Caller lacks the required observation operation grant.");

    public static readonly KernelError NotFound =
        new("K.Observation.NotFound", 404, "The specified observation was not found.");

    public static readonly KernelError WithdrawalReasonRequired =
        new("K.Observation.WithdrawalReasonRequired", 422, "A nonblank reason is required to withdraw an observation group.");
}

/// <summary>
/// Workspace/exchange parity projection of a predecessor/successor pair derived non-destructively over
/// <c>ADR-2621</c> insert-only <see cref="ObservationRevision"/> rows (<c>WORK-FEAT-757</c>, <c>WORK-ADR-706</c>).
/// </summary>
public sealed record AmendedObservationProjection(
    ObservationId ObservationId,
    bool Amended,
    bool PredecessorVoided,
    Guid SuccessorRevisionId,
    int SuccessorRevisionNumber,
    ObservationValue CurrentValue,
    Guid? PredecessorRevisionId,
    int? PredecessorRevisionNumber,
    string? PredecessorVoidReason);

/// <summary>Filter shared identically by observation list and unpaged count queries (<c>WORK-FEAT-760</c>).</summary>
public sealed record ObservationQueryFilter(
    TenantId TenantId,
    ParticipantId? ParticipantId = null,
    string? ConceptCode = null,
    bool IncludeVoided = false,
    int Page = 1,
    int PageSize = 50,
    bool SortDescending = false);

/// <summary>Tracked observation entry supporting group hierarchy and withdrawal state (<c>WORK-FEAT-759</c>, <c>760</c>).</summary>
public sealed class ManagedObservationEntry
{
    public ManagedObservationEntry(
        Observation observation,
        string conceptCode,
        ObservationId? parentGroupId = null)
    {
        Observation = observation;
        ConceptCode = conceptCode;
        ParentGroupId = parentGroupId ?? observation.ParentGroupId;
    }

    public Observation Observation { get; }

    public ObservationId Id => Observation.Id;

    public TenantId TenantId => Observation.TenantId;

    public ParticipantId ParticipantId => Observation.ParticipantId;

    public string ConceptCode { get; }

    public ObservationId? ParentGroupId { get; }

    public bool IsVoided { get; private set; }

    public string? VoidReason { get; private set; }

    public string? VoidedBy { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    internal void Withdraw(string reason, string actorId, DateTimeOffset at)
    {
        IsVoided = true;
        VoidReason = reason;
        VoidedBy = actorId;
        VoidedAt = at;
    }
}

/// <summary>Result of withdrawing a grouped observation and its active members (<c>WORK-FEAT-759</c>).</summary>
public sealed record GroupWithdrawalResult(
    ObservationId GroupId,
    IReadOnlyList<ObservationId> NewlyVoidedMemberIds);

/// <summary>Persistence port for <c>bc-09</c> observation parity operations.</summary>
public interface IObservationParityStore
{
    Task<ManagedObservationEntry?> FindAsync(TenantId tenantId, ObservationId observationId, CancellationToken ct);

    Task<IReadOnlyList<ManagedObservationEntry>> ListGroupMembersAsync(TenantId tenantId, ObservationId groupId, CancellationToken ct);

    Task<IReadOnlyList<ManagedObservationEntry>> ListByTenantAsync(TenantId tenantId, CancellationToken ct);

    Task SaveBatchAsync(IReadOnlyList<ManagedObservationEntry> entries, CancellationToken ct);
}

/// <summary>
/// Kernel application service implementing <c>WORK-FEAT-757</c> (ADR-2621 parity projection adapter),
/// <c>WORK-FEAT-759</c> (atomic grouped observation withdrawal), and <c>WORK-FEAT-760</c> (filter-mirrored unpaged counts).
/// </summary>
public sealed class ObservationParityService(IObservationParityStore store, IClock clock)
{
    /// <summary>
    /// Amends a final structured observation using <c>ADR-2621</c> insert-only revisions while projecting
    /// predecessor-void / successor-reference semantics (<c>WORK-FEAT-757</c>, <c>WORK-ADR-706</c>).
    /// Unchanged saves emit no new revision and void no predecessor.
    /// </summary>
    public async Task<CommandResult<AmendedObservationProjection>> AmendFinalObservationAsync(
        TenantId tenantId,
        ObservationId observationId,
        ObservationValue proposedValue,
        string reasonForChange,
        string actorId,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(ObservationParityCapabilities.CorrectObservation))
        {
            return ObservationParityErrors.Unauthorized;
        }

        var entry = await store.FindAsync(tenantId, observationId, ct).ConfigureAwait(false);
        if (entry is null)
        {
            return ObservationParityErrors.NotFound;
        }

        var observation = entry.Observation;
        var latestBefore = observation.Revisions[^1];

        // Boundary case (WORK-FEAT-757): unchanged value -> no new revision, no predecessor newly voided.
        if (proposedValue == observation.Value)
        {
            return CommandResult<AmendedObservationProjection>.Success(
                new AmendedObservationProjection(
                    observation.Id,
                    Amended: false,
                    PredecessorVoided: false,
                    SuccessorRevisionId: latestBefore.Id,
                    SuccessorRevisionNumber: latestBefore.Number,
                    CurrentValue: observation.Value,
                    PredecessorRevisionId: null,
                    PredecessorRevisionNumber: null,
                    PredecessorVoidReason: null));
        }

        if (observation.Correct(proposedValue, reasonForChange, actorId, clock.UtcNow) is { } error)
        {
            return error;
        }

        await store.SaveBatchAsync([entry], ct).ConfigureAwait(false);
        var successor = observation.Revisions[^1];

        return CommandResult<AmendedObservationProjection>.Success(
            new AmendedObservationProjection(
                observation.Id,
                Amended: true,
                PredecessorVoided: true,
                SuccessorRevisionId: successor.Id,
                SuccessorRevisionNumber: successor.Number,
                CurrentValue: successor.Value,
                PredecessorRevisionId: latestBefore.Id,
                PredecessorRevisionNumber: latestBefore.Number,
                PredecessorVoidReason: successor.ReasonForChange));
    }

    /// <summary>
    /// Atomically withdraws a grouped observation and ONLY its active members with a nonblank reason (<c>WORK-FEAT-759</c>).
    /// Rejects blank reasons without mutating any group or member state.
    /// </summary>
    public async Task<CommandResult<GroupWithdrawalResult>> WithdrawGroupAsync(
        TenantId tenantId,
        ObservationId groupId,
        string? reason,
        string actorId,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(ObservationParityCapabilities.WithdrawObservation))
        {
            return ObservationParityErrors.Unauthorized;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return ObservationParityErrors.WithdrawalReasonRequired;
        }

        var group = await store.FindAsync(tenantId, groupId, ct).ConfigureAwait(false);
        if (group is null)
        {
            return ObservationParityErrors.NotFound;
        }

        var trimmedReason = reason.Trim();
        var at = clock.UtcNow;
        var members = await store.ListGroupMembersAsync(tenantId, groupId, ct).ConfigureAwait(false);
        var activeMembers = members.Where(m => !m.IsVoided).ToArray();

        var toSave = new List<ManagedObservationEntry>(activeMembers.Length + 1);
        if (!group.IsVoided)
        {
            group.Withdraw(trimmedReason, actorId, at);
            toSave.Add(group);
        }

        var newlyVoided = new List<ObservationId>(activeMembers.Length);
        foreach (var member in activeMembers)
        {
            member.Withdraw(trimmedReason, actorId, at);
            toSave.Add(member);
            newlyVoided.Add(member.Id);
        }

        await store.SaveBatchAsync(toSave, ct).ConfigureAwait(false);
        return CommandResult<GroupWithdrawalResult>.Success(new GroupWithdrawalResult(groupId, newlyVoided));
    }

    /// <summary>Lists observations matching <paramref name="filter"/> with paging and sorting (<c>WORK-FEAT-760</c>).</summary>
    public async Task<CommandResult<IReadOnlyList<ManagedObservationEntry>>> ListObservationsAsync(
        ObservationQueryFilter filter,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(ObservationParityCapabilities.ReadObservation))
        {
            return ObservationParityErrors.Unauthorized;
        }

        var all = await store.ListByTenantAsync(filter.TenantId, ct).ConfigureAwait(false);
        var matched = ApplyFilterPredicate(all, filter);
        var ordered = filter.SortDescending
            ? matched.OrderByDescending(o => o.Observation.ObservedAt)
            : matched.OrderBy(o => o.Observation.ObservedAt);

        int skip = Math.Max(0, (Math.Max(1, filter.Page) - 1) * Math.Max(1, filter.PageSize));
        int take = Math.Max(1, filter.PageSize);
        return CommandResult<IReadOnlyList<ManagedObservationEntry>>.Success(ordered.Skip(skip).Take(take).ToArray());
    }

    /// <summary>
    /// Returns the unpaged observation count sharing the exact filter predicate, withdrawal exclusion,
    /// explicit voided inclusion, and authority denial as <see cref="ListObservationsAsync"/> (<c>WORK-FEAT-760</c>).
    /// </summary>
    public async Task<CommandResult<int>> CountObservationsAsync(
        ObservationQueryFilter filter,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(ObservationParityCapabilities.ReadObservation))
        {
            return ObservationParityErrors.Unauthorized;
        }

        var all = await store.ListByTenantAsync(filter.TenantId, ct).ConfigureAwait(false);
        int count = ApplyFilterPredicate(all, filter).Count();
        return CommandResult<int>.Success(count);
    }

    private static IEnumerable<ManagedObservationEntry> ApplyFilterPredicate(
        IEnumerable<ManagedObservationEntry> source,
        ObservationQueryFilter filter) =>
        source.Where(entry =>
            entry.TenantId == filter.TenantId
            && (filter.IncludeVoided || !entry.IsVoided)
            && (filter.ParticipantId is null || entry.ParticipantId == filter.ParticipantId.Value)
            && (string.IsNullOrWhiteSpace(filter.ConceptCode)
                || string.Equals(entry.ConceptCode, filter.ConceptCode, StringComparison.Ordinal)));
}
