using System;
using System.Collections.Generic;

using Cadence.Core.Domain;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>
/// Read-only transaction state exposed to <see cref="IKernelMultiAggregateRule"/> implementations when validating
/// K-TX-1 aggregate claims and ordering changed aggregates for audit stamping.
/// </summary>
internal sealed record KernelMultiAggregateContext(
    CommandExecution Execution,
    IReadOnlySet<(Type Type, string Key)> Claimed,
    CollectionInstanceId? Collection,
    bool ScopeLocked,
    NodeRef? LockedScope);

/// <summary>
/// Self-contained K-TX-1 multi-aggregate exception rule composed into <see cref="KernelCommandTransaction"/> via DI.
/// </summary>
internal interface IKernelMultiAggregateRule
{
    /// <summary>Deterministic evaluation order (lower runs first).</summary>
    int Order => 0;

    /// <summary>
    /// Evaluates whether this rule governs claiming <paramref name="type"/>/<paramref name="key"/>.
    /// Returns <see langword="true"/> when the rule applies and permits the claim; throws
    /// <see cref="InvalidOperationException"/> when the rule applies and rejects the claim; returns
    /// <see langword="false"/> when this rule does not apply.
    /// </summary>
    bool TryClaim(KernelMultiAggregateContext context, Type type, string key);

    /// <summary>
    /// Evaluates whether this rule governs ordering <paramref name="changed"/> for stamping.
    /// Returns <see langword="true"/> with <paramref name="ordered"/> when this rule applies; throws
    /// <see cref="InvalidOperationException"/> when the rule applies and the change set violates K-TX-1; returns
    /// <see langword="false"/> when this rule does not apply.
    /// </summary>
    bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered);

    /// <summary>
    /// The aggregate <paramref name="domainEvent"/> is about, among <paramref name="changed"/> as this rule ordered them,
    /// or <see langword="null"/> when it is about the command's primary aggregate.
    /// </summary>
    ChangedAggregate? SubjectOf(object domainEvent, IReadOnlyList<ChangedAggregate> changed) => null;
}
