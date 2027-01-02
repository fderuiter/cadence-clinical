using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Events;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>Snapshot of one stamped aggregate written inside a command transaction.</summary>
internal sealed record ChangedAggregate(
    string Type,
    string Id,
    long Version,
    string Action,
    string Changes,
    NodeRef? Subject,
    bool Derived);

/// <summary>
/// Pure staging helpers for aggregate GxP audit stamping, provenance activities, domain events/outbox envelopes,
/// and Merkle audit chain links inside <see cref="KernelCommandTransaction"/> (zero <c>SaveChanges*</c> calls).
/// </summary>
internal static class KernelAuditAndEventStager
{
    public const string DecisionDeniedEvent = "DecisionDenied";

    public static ChangedAggregate Stamp(
        CommandExecution execution,
        EntityEntry<AggregateRootBase> entry,
        string? module)
    {
        var aggregate = entry.Entity;
        string action;
        string changes;
        switch (entry.State)
        {
            case EntityState.Added:
                aggregate.CreatedAt = execution.RecordedAt.UtcDateTime;
                aggregate.CreatedBy = execution.Actor.Id;
                aggregate.ReasonForChange = execution.Command.ReasonForChange;
                aggregate.VersionIndex = 1;
                action = "Created";
                changes = Serialize(new SortedDictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["after"] = Snapshot(entry, modifiedOnly: false, original: false),
                });
                break;
            case EntityState.Modified:
                aggregate.ModifiedAt = execution.RecordedAt.UtcDateTime;
                aggregate.ModifiedBy = execution.Actor.Id;
                aggregate.ReasonForChange = execution.Command.ReasonForChange;
                aggregate.VersionIndex++;
                action = "Updated";
                changes = Serialize(new SortedDictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["before"] = Snapshot(entry, modifiedOnly: true, original: true),
                    ["after"] = Snapshot(entry, modifiedOnly: true, original: false),
                });
                break;
            default:
                action = "Deleted";
                changes = Serialize(new SortedDictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["before"] = Snapshot(entry, modifiedOnly: false, original: true),
                });
                break;
        }

        // A module aggregate is a lineage node only once its identifier type has a registered node kind (ADR-2481).
        var subject = entry.Metadata.FindPrimaryKey()?.Properties is [var key]
            && entry.Property(key.Name).CurrentValue is IEntityId id
            && (module is null || NodeKinds.IdentifierTypes.Contains(id.GetType()))
            ? NodeRef.For(id, aggregate.VersionIndex)
            : null;
        var derived = entry.Metadata.ClrType.IsDefined(typeof(DerivedObjectAttribute), inherit: false);
        var type = module is null ? entry.Metadata.ClrType.Name : $"{module}.{entry.Metadata.ClrType.Name}";
        return new ChangedAggregate(type, KeyText(entry), aggregate.VersionIndex, action, changes, subject, derived);
    }

    public static void AddProvenance(
        KernelDbContext db,
        CommandExecution execution,
        IReadOnlyList<(object Event, DateTimeOffset? OccurredValid)> events,
        string outcome,
        ChangedAggregate? aggregate,
        AuthorizationDecision? decision,
        NodeRef? proposal) =>
        db.ProvenanceActivities.Add(new ProvenanceActivityRecord
        {
            Id = execution.ActivityId,
            TenantId = execution.Command.TenantId,
            CommandType = execution.CommandType,
            ActorId = execution.Actor.Id,
            ActorKind = execution.Actor.Kind,
            RequestedBy = execution.Actor.RequestedBy?.Id,
            DelegatedClientId = execution.Metadata.DelegatedClientId,
            OccurredValid = ResolveOccurredValid(execution, events),
            RecordedAt = execution.RecordedAt,
            ReasonForChange = execution.Command.ReasonForChange,
            IdempotencyKey = execution.Command.IdempotencyKey,
            Outcome = outcome,
            AggregateType = aggregate?.Type,
            AggregateId = aggregate?.Id,
            AggregateVersion = aggregate?.Version,
            CorrelationId = execution.Metadata.CorrelationId,
            CausationId = execution.Metadata.CausationId,
            ProposalId = outcome == "Committed" ? proposal?.Id : null,
            Authorization = decision is null
                ? null
                : JsonSerializer.Serialize(
                    new { permitted = decision.Permitted, reason = decision.Reason, conditions = Conditions(decision) },
                    KernelCommandPipelineJson.Options),
        });

    public static void AddEvent(
        KernelDbContext db,
        CommandExecution execution,
        string type,
        int schemaVersion,
        JsonElement payload,
        DateTimeOffset? occurredValid,
        NodeRef? subject = null)
    {
        var currentActivity = System.Diagnostics.Activity.Current;
        string? traceParent = currentActivity?.Id is { Length: > 0 and <= 128 } id ? id : null;
        string? traceState = null;
        if (currentActivity?.TraceStateString is { Length: > 0 } ts)
        {
            traceState = ts.Length <= 512 ? ts : ts[..512];
        }

        var envelope = new EventEnvelope(
            Guid.CreateVersion7(),
            type,
            schemaVersion,
            execution.Command.TenantId,
            occurredValid,
            execution.RecordedAt,
            execution.Actor.Id,
            execution.ActivityId,
            execution.Metadata.CorrelationId,
            execution.Metadata.CausationId,
            payload,
            subject,
            traceParent,
            traceState);

        db.DomainEvents.Add(new DomainEventRecord
        {
            EventId = envelope.EventId,
            TenantId = envelope.Tenant,
            Type = envelope.Type,
            SchemaVersion = envelope.SchemaVersion,
            OccurredValid = envelope.OccurredValid,
            Recorded = envelope.Recorded,
            ActorId = envelope.Actor,
            ActivityId = envelope.ActivityId,
            CorrelationId = envelope.CorrelationId,
            CausationId = envelope.CausationId,
            Payload = payload.GetRawText(),
        });

        string streamKey;
        if (subject is not null)
        {
            streamKey = subject.Unversioned().ToString();
        }
        else if (string.Equals(type, DecisionDeniedEvent, StringComparison.Ordinal))
        {
            streamKey = $"activity:{execution.ActivityId:D}";
        }
        else
        {
            streamKey = $"tenant:{envelope.Tenant}";
        }

        db.OutboxMessages.Add(new OutboxMessageRecord
        {
            Id = Guid.CreateVersion7(),
            EventId = envelope.EventId,
            TenantId = envelope.Tenant,
            StreamKey = streamKey,
            Type = envelope.Type,
            Envelope = JsonSerializer.Serialize(envelope, KernelCommandPipelineJson.Options),
            EnqueuedAt = envelope.Recorded,
            TraceParent = traceParent,
            TraceState = traceState,
        });
    }

    public static async Task<AuditEntryRecord> AppendAuditAsync(
        KernelDbContext db,
        CommandExecution execution,
        IReadOnlyList<(object Event, DateTimeOffset? OccurredValid)> events,
        string action,
        ChangedAggregate? aggregate,
        CancellationToken cancellationToken,
        string? changes = null,
        string outcome = "Committed")
    {
        var tenant = execution.Command.TenantId.Value;
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO kernel.audit_chain_heads (tenant_id, last_sequence, last_hash) VALUES ({tenant}, 0, '') ON CONFLICT (tenant_id) DO NOTHING",
            cancellationToken).ConfigureAwait(false);
        var head = await db.AuditChainHeads
            .FromSql($"SELECT * FROM kernel.audit_chain_heads WHERE tenant_id = {tenant} FOR UPDATE")
            .SingleAsync(cancellationToken).ConfigureAwait(false);

        var link = new AuditEntryRecord
        {
            Id = Guid.CreateVersion7(),
            TenantId = execution.Command.TenantId,
            Sequence = head.LastSequence + 1,
            RecordedAt = execution.RecordedAt,
            OccurredValid = ResolveOccurredValid(execution, events),
            ActorId = execution.Actor.Id,
            DelegatedClientId = execution.Metadata.DelegatedClientId,
            Action = action,
            Outcome = outcome,
            AggregateType = aggregate?.Type,
            AggregateId = aggregate?.Id,
            AggregateVersion = aggregate?.Version,
            ReasonForChange = execution.Command.ReasonForChange,
            ActivityId = execution.ActivityId,
            Changes = changes ?? aggregate?.Changes ?? "{}",
            PredecessorHash = head.LastHash,
            HashVersion = KernelAuditHash.EnvelopeV2,
        };
        link.Hash = KernelAuditHash.Compute(link);

        db.AuditEntries.Add(link);
        head.LastSequence = link.Sequence;
        head.LastHash = link.Hash;
        return link;
    }

    public static object Conditions(AuthorizationDecision decision) =>
        decision.Conditions.Select(c => new { c.Code, c.Description, c.Met, evidence = c.Evidence.Select(e => e.ToString()) });

    public static string KeyText(EntityEntry entry) =>
        string.Join("|", entry.Metadata.FindPrimaryKey()!.Properties.Select(p => KeyText(entry.Property(p.Name).CurrentValue!)));

    public static string KeyText(object id) => id is IEntityId entityId ? entityId.Value.ToString("D") : id.ToString()!;

    private static DateTimeOffset? ResolveOccurredValid(
        CommandExecution execution,
        IReadOnlyList<(object Event, DateTimeOffset? OccurredValid)> events)
    {
        if (execution.Metadata.OccurredValid is { } explicitOccurred)
        {
            return KernelTimestamps.ToStoredPrecision(explicitOccurred);
        }

        foreach (var (_, occurred) in events)
        {
            if (occurred is { } eventOccurred)
            {
                return KernelTimestamps.ToStoredPrecision(eventOccurred);
            }
        }

        return null;
    }

    private static SortedDictionary<string, object?> Snapshot(EntityEntry entry, bool modifiedOnly, bool original)
    {
        var values = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in entry.Properties)
        {
            if (modifiedOnly && !property.IsModified)
            {
                continue;
            }

            values[property.Metadata.Name] = original ? property.OriginalValue : property.CurrentValue;
        }

        foreach (var complex in entry.ComplexProperties)
        {
            foreach (var property in complex.Properties.Where(p => !modifiedOnly || p.IsModified))
            {
                values[$"{complex.Metadata.Name}.{property.Metadata.Name}"] = original ? property.OriginalValue : property.CurrentValue;
            }
        }

        return values;
    }

    private static string Serialize(object value) => JsonSerializer.Serialize(value, KernelCommandPipelineJson.Options);
}
