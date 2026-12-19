using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Trust;

/// <summary>
/// K-TX-1 multi-aggregate rule (ADR-2621) permitting a scope-locked lock or lock-release command to atomically add a
/// lock/release <see cref="Assertion"/> and its bound <see cref="Attestation"/>.
/// </summary>
internal sealed class SignedLockAssertionMultiAggregateRule : IKernelMultiAggregateRule
{
    public int Order => 40;

    public bool TryClaim(KernelMultiAggregateContext context, Type type, string key) =>
        context.ScopeLocked
        && (type == typeof(Assertion) || type == typeof(Attestation))
        && context.Claimed.All(c => c.Type == typeof(Assertion) || c.Type == typeof(Attestation))
        && !context.Claimed.Any(c => c.Type == type && c.Key != key);

    public bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered)
    {
        if (changed.Count <= 1 || !context.ScopeLocked)
        {
            ordered = [];
            return false;
        }

        if (changed.Count == 2)
        {
            var assertionEntry = changed.SingleOrDefault(c => c.Module is null && c.Entry.State == EntityState.Added && c.Entry.Entity is Assertion);
            var attestationEntry = changed.SingleOrDefault(c => c.Module is null && c.Entry.State == EntityState.Added && c.Entry.Entity is Attestation);
            if (assertionEntry.Entry?.Entity is Assertion assertion
                && attestationEntry.Entry?.Entity is Attestation attestation
                && (assertion.IsLock || assertion.RetractsId is not null)
                && assertion.AttestationId == attestation.Id
                && attestation.TargetKind == NodeKinds.Assertion
                && attestation.TargetId == assertion.Id.Value)
            {
                ordered = [assertionEntry, attestationEntry];
                return true;
            }
        }

        throw new InvalidOperationException(
            $"K-TX-1: {context.Execution.CommandType} may add only a lock/release assertion and its bound attestation under a scope lock (ADR-2621).");
    }
}
